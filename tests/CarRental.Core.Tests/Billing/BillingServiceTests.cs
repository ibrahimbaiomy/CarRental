using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Handovers;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Billing;

// Fixture settings: tax 14 %, cancellation 10 % after a 48 h free window, taxable. Cars default to a
// 1000 daily price and a 2000 deposit. One database and one fake clock; tests run one at a time.
public class BillingServiceTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public BillingServiceTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    [Theory]
    [InlineData(AppRoles.Admin, PaymentMethod.Card, null)]
    [InlineData(AppRoles.Accountant, PaymentMethod.Card, null)]
    [InlineData(AppRoles.Reception, PaymentMethod.Cash, null)]
    [InlineData(AppRoles.Reception, PaymentMethod.Card, BillingErrors.MethodNotAllowed)]
    [InlineData(AppRoles.Accountant, PaymentMethod.Online, BillingErrors.MethodNotAllowed)]
    [InlineData(AppRoles.Operations, PaymentMethod.Cash, CommonErrors.Forbidden)]
    [InlineData(AppRoles.Customer, PaymentMethod.Cash, CommonErrors.Forbidden)]
    public async Task Payments_follow_the_role_matrix(string role, PaymentMethod method, string? error)
    {
        var id = await ConfirmedAsync(3);
        _data.ActAsStaff(role);
        try
        {
            var result = await Pay(id, 100m, method);
            Assert.Equal(error, result.Errors.SingleOrDefault()?.Code);
        }
        finally
        {
            _data.ActAsStaff();
        }
    }

    [Fact]
    public async Task A_payment_is_at_most_the_balance_and_paying_it_all_marks_the_invoice_paid()
    {
        var id = await ConfirmedAsync(3); // 1000 + 14 % = 1140
        _data.ActAsStaff(AppRoles.Accountant);

        Assert.Equal(BillingErrors.AmountAboveBalance, (await Pay(id, 1140.01m)).Errors.Single().Code);
        Assert.Equal(BillingErrors.AmountInvalid, (await Pay(id, 10.001m)).Errors.Single().Code);
        Assert.True((await Pay(id, 140m, notes: "  first part ")).IsSuccess);
        Assert.Equal(InvoiceStatus.PartiallyPaid, (await CurrentAsync(id)).Status);
        Assert.True((await Pay(id, 1000m, PaymentMethod.Card)).IsSuccess);

        var billing = await BillingAsync(id);
        Assert.Equal(InvoiceStatus.Paid, billing.Invoices.Single().Status);
        Assert.Equal((1140m, 1140m, 0m, 0m), (billing.Money.Due, billing.Money.NetPaid, billing.Money.BalanceDue, billing.Money.RefundDue));
        Assert.Equal(["first part", null], billing.Payments.Select(p => p.Notes));
        Assert.All(billing.Payments, p => Assert.Equal(billing.Invoices.Single().Number, p.InvoiceNumber));
        Assert.Equal(BillingErrors.NothingDue, (await Pay(id, 1m)).Errors.Single().Code);
        _data.ActAsStaff();
    }

    [Fact]
    public async Task A_staff_payment_emails_the_renter_a_receipt_but_the_deposit_does_not()
    {
        var customer = await _data.LicensedCustomerAsync($"pay.{Guid.NewGuid():N}@test.local");
        var request = Request(await _data.CarAsync(1000m, 500m), 3, confirmNow: true);
        request.CustomerId = customer;
        var created = await _data.Bookings().CreateAsync(request);
        Assert.True(created.IsSuccess, string.Join(", ", created.Errors.Select(e => e.Code)));
        var id = created.Value.Id;

        Assert.True((await Pay(id, 140m)).IsSuccess);
        await ToPickupAsync(id);
        Assert.True((await PickupAsync(id, PaymentMethod.Cash)).IsSuccess);

        await using var db = await _data.DbAsync();
        var receipts = await db.Notifications.Where(n => n.RelatedEntityId == id && n.TemplateKey == CarRental.Core.Notifications.NotificationTemplateKeys.PaymentReceived).ToListAsync();
        var receipt = Assert.Single(receipts);
        Assert.Contains(140m.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo(receipt.Language == "en" ? "en-US" : "ar-EG")), receipt.Body);
    }

    [Fact]
    public async Task A_payment_on_a_pending_booking_waits_for_the_invoice()
    {
        var created = await _data.Bookings().CreateAsync(Request(await _data.CarAsync(), 3));
        var id = created.Value.Id;

        Assert.True((await Pay(id, 500m)).IsSuccess);
        var billing = await BillingAsync(id);
        Assert.Empty(billing.Invoices);
        Assert.Equal((1140m, 640m), (billing.Money.Due, billing.Money.BalanceDue));
        Assert.Null(billing.Payments.Single().InvoiceNumber);
    }

    [Fact]
    public async Task A_stale_screen_and_two_payments_at_once_never_overpay()
    {
        var id = await ConfirmedAsync(3);
        var seen = await _data.VersionAsync(id);
        Assert.True((await Billing().RecordPaymentAsync(id, new PaymentRecordDto { Amount = 100m }, seen)).IsSuccess);
        Assert.Equal(CommonErrors.ConcurrencyConflict,
            (await Billing().RecordPaymentAsync(id, new PaymentRecordDto { Amount = 100m }, seen)).Errors.Single().Code);

        // Both read the same version and balance (1040); only one may record the full balance.
        var version = await _data.VersionAsync(id);
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            Task.Run(() => Billing().RecordPaymentAsync(id, new PaymentRecordDto { Amount = 1040m }, version))));

        Assert.Single(results, r => r.IsSuccess);
        Assert.Equal(1140m, (await BillingAsync(id)).Money.NetPaid);
    }

    [Fact]
    public async Task Refunds_are_limited_to_what_the_booking_no_longer_owes()
    {
        var id = await ConfirmedAsync(1); // inside the free window: 10 % fee = 100 + 14 tax
        await Pay(id, 300m);
        _data.ActAsStaff(AppRoles.Accountant);
        Assert.Equal(BillingErrors.NothingToRefund, (await Refund(id, 10m)).Errors.Single().Code);

        _data.ActAsStaff();
        Assert.True((await _data.Bookings().CancelAsync(id, "Changed plans", await _data.VersionAsync(id))).IsSuccess);
        Assert.Equal(CommonErrors.Forbidden, (await Refund(id, 10m)).Errors.Single().Code); // Reception

        _data.ActAsStaff(AppRoles.Accountant);
        Assert.Equal(186m, (await BillingAsync(id)).Money.RefundDue);
        Assert.Equal(BillingErrors.AmountAboveRefundable, (await Refund(id, 186.01m)).Errors.Single().Code);
        Assert.True((await Refund(id, 186m, PaymentMethod.Online)).IsSuccess); // refunded in the gateway dashboard

        var billing = await BillingAsync(id);
        var fee = billing.Invoices.Single(i => i.Type == InvoiceType.CancellationFee);
        Assert.Equal((InvoiceStatus.Paid, 114m), (fee.Status, fee.Paid));
        Assert.Equal((0m, 0m), (billing.Money.RefundDue, billing.Money.BalanceDue));
        Assert.Equal((PaymentKind.Refund, PaymentMethod.Online, fee.Number), (billing.Payments.Last().Kind, billing.Payments.Last().Method, billing.Payments.Last().InvoiceNumber));
        _data.ActAsStaff();
    }

    [Fact]
    public async Task Pickup_collects_the_deposit_apart_from_the_invoice()
    {
        var id = await ConfirmedAsync(1, deposit: 2000m);
        await ToPickupAsync(id);
        Assert.Equal(BillingErrors.MethodNotAllowed,
            (await PickupAsync(id, PaymentMethod.Online)).Errors.Single().Code); // never online (D40)

        Assert.True((await PickupAsync(id, PaymentMethod.Card)).IsSuccess);

        var billing = await BillingAsync(id);
        var deposit = billing.Payments.Single();
        Assert.Equal((PaymentKind.Deposit, PaymentMethod.Card, 2000m, null), (deposit.Kind, deposit.Method, deposit.Amount, deposit.InvoiceNumber));
        Assert.Equal((2000m, 1140m, 1140m), (billing.Money.DepositHeld, billing.Money.Due, billing.Money.BalanceDue));
        Assert.Equal(InvoiceStatus.Issued, billing.Invoices.Single().Status);
    }

    [Fact]
    public async Task No_deposit_row_when_the_category_has_no_deposit()
    {
        var id = await ConfirmedAsync(1, deposit: 0m);
        await ToPickupAsync(id);
        Assert.True((await PickupAsync(id, PaymentMethod.Online)).IsSuccess); // the method is ignored without a deposit
        Assert.Empty((await BillingAsync(id)).Payments);
    }

    [Fact]
    public async Task Return_applies_the_deposit_to_the_unpaid_amount_and_refunds_the_rest()
    {
        var id = await ConfirmedAsync(1, deposit: 2000m);
        await ToPickupAsync(id);
        Assert.True((await PickupAsync(id, PaymentMethod.Cash)).IsSuccess);
        Assert.True((await Pay(id, 1140m)).IsSuccess); // the rental is paid in full

        Assert.Equal(2000m, (await _data.Bookings().PreviewReturnAsync(id, null)).Value.DepositHeld);
        var dto = new HandoverReturnDto
        {
            Odometer = 100,
            ExtraCharges = [new ExtraChargeDto { Description = "Cleaning", Amount = 500m }], // 500 + 70 tax unpaid
            DepositRefundMethod = PaymentMethod.Card,
        };
        Assert.True((await _data.Bookings().ReturnAsync(id, dto, await _data.VersionAsync(id))).IsSuccess);

        var billing = await BillingAsync(id);
        var invoice = billing.Invoices.Single();
        Assert.Equal((1710m, 1710m, InvoiceStatus.Paid), (invoice.Total, invoice.Paid, invoice.Status));
        var applied = billing.Payments.Single(p => p.Kind == PaymentKind.DepositApplied);
        var refunded = billing.Payments.Single(p => p.Kind == PaymentKind.DepositRefund);
        Assert.Equal((570m, PaymentMethod.Cash, invoice.Number), (applied.Amount, applied.Method, applied.InvoiceNumber));
        Assert.Equal((1430m, PaymentMethod.Card, null), (refunded.Amount, refunded.Method, refunded.InvoiceNumber));
        Assert.Equal((0m, 0m, 0m), (billing.Money.DepositHeld, billing.Money.BalanceDue, billing.Money.RefundDue));
    }

    [Fact]
    public async Task Return_can_refund_the_whole_deposit_and_leave_the_balance_open()
    {
        var id = await ConfirmedAsync(1, deposit: 1000m);
        await ToPickupAsync(id);
        Assert.True((await PickupAsync(id, PaymentMethod.Cash)).IsSuccess);

        var dto = new HandoverReturnDto { Odometer = 100, ApplyDepositToBalance = false };
        Assert.True((await _data.Bookings().ReturnAsync(id, dto, await _data.VersionAsync(id))).IsSuccess);

        var billing = await BillingAsync(id);
        Assert.Equal(1000m, billing.Payments.Single(p => p.Kind == PaymentKind.DepositRefund).Amount);
        Assert.Equal((0m, 1140m), (billing.Money.DepositHeld, billing.Money.BalanceDue));
    }

    [Fact]
    public async Task Reissue_voids_with_a_reason_and_moves_the_payments_to_the_corrected_invoice()
    {
        var id = await ConfirmedAsync(3);
        await Pay(id, 500m);
        var first = await CurrentAsync(id);
        var dto = new InvoiceReissueDto
        {
            Reason = "  Agreed discount ",
            Lines =
            [
                new InvoiceLineEditDto { Kind = InvoiceLineKind.Rental, Quantity = 1, UnitPrice = 800m },
                new InvoiceLineEditDto { Kind = InvoiceLineKind.Extra, Description = "Child seat", Quantity = 2, UnitPrice = 50m, IsTaxable = false },
            ],
        };

        Assert.Equal(CommonErrors.Forbidden, (await Billing().ReissueAsync(first.Id, dto, first.RowVersion)).Errors.Single().Code); // Reception
        _data.ActAsStaff(AppRoles.Accountant);
        var invalid = new InvoiceReissueDto { Reason = " ", Lines = [new InvoiceLineEditDto { Kind = InvoiceLineKind.Extra, UnitPrice = 1m }] };
        Assert.Equal([BillingErrors.ReasonRequired, BillingErrors.LineInvalid],
            (await Billing().ReissueAsync(first.Id, invalid, first.RowVersion)).Errors.Select(e => e.Code));
        Assert.Equal(CommonErrors.ConcurrencyConflict, (await Billing().ReissueAsync(first.Id, dto, [1, 2, 3])).Errors.Single().Code);

        var result = await Billing().ReissueAsync(first.Id, dto, first.RowVersion);
        Assert.True(result.IsSuccess);

        await using var db = await _data.DbAsync();
        var voided = await db.Invoices.AsNoTracking().SingleAsync(i => i.Id == first.Id);
        Assert.Equal((InvoiceStatus.Void, InvoiceVoidCause.Correction, "Agreed discount"), (voided.Status, voided.VoidCause, voided.VoidReason));
        var next = await db.Invoices.AsNoTracking().Include(i => i.Lines).SingleAsync(i => i.Id == result.Value);
        Assert.Equal((InvoiceType.Rental, 900m, 112m, 1012m, InvoiceStatus.PartiallyPaid), (next.Type, next.Subtotal, next.TaxAmount, next.Total, next.Status));
        Assert.Equal("Child seat", next.Lines.Single(l => l.Kind == InvoiceLineKind.Extra).Description);
        Assert.Equal(next.Id, (await db.Payments.AsNoTracking().SingleAsync(p => p.BookingId == id)).InvoiceId);
        Assert.Equal(BillingErrors.InvoiceVoid, (await Billing().ReissueAsync(first.Id, dto, voided.RowVersion)).Errors.Single().Code);
        _data.ActAsStaff();
    }

    // ---------- helpers ----------

    private BillingService Billing() => _core.CreateScope().ServiceProvider.GetRequiredService<BillingService>();

    private BookingRequestDto Request(int car, int daysFromToday, bool confirmNow = false) => new()
    {
        CarId = car,
        CustomerId = _data.LicensedCustomerAsync().GetAwaiter().GetResult(),
        PickupLocal = _data.LocalAt(daysFromToday, 10),
        ReturnLocal = _data.LocalAt(daysFromToday + 1, 10),
        ConfirmNow = confirmNow,
    };

    /// <summary>A one-day booking (1000 + 14 % tax) confirmed at creation, picked up in <paramref name="daysFromToday"/> days.</summary>
    private async Task<int> ConfirmedAsync(int daysFromToday, decimal deposit = 2000m)
    {
        var result = await _data.Bookings().CreateAsync(Request(await _data.CarAsync(1000m, deposit), daysFromToday, confirmNow: true));
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(e => e.Code)));
        return result.Value.Id;
    }

    private async Task<Result> Pay(int id, decimal amount, PaymentMethod method = PaymentMethod.Cash, string? notes = null) =>
        await Billing().RecordPaymentAsync(id, new PaymentRecordDto { Amount = amount, Method = method, Notes = notes }, await _data.VersionAsync(id));

    private async Task<Result> Refund(int id, decimal amount, PaymentMethod method = PaymentMethod.Cash) =>
        await Billing().RecordRefundAsync(id, new RefundRecordDto { Amount = amount, Method = method }, await _data.VersionAsync(id));

    private async Task ToPickupAsync(int id) => _core.Time.Advance((await _data.LoadAsync(id)).PickupDate - Now);

    private async Task<Result> PickupAsync(int id, PaymentMethod method) =>
        await _data.Bookings().PickupAsync(id, new HandoverPickupDto { Odometer = 10, DepositMethod = method }, await _data.VersionAsync(id));

    private async Task<BookingBillingDto> BillingAsync(int id) => (await Billing().GetBookingBillingAsync(id)).Value;

    private async Task<Invoice> CurrentAsync(int bookingId)
    {
        await using var db = await _data.DbAsync();
        return await db.Invoices.AsNoTracking().SingleAsync(i => i.BookingId == bookingId && i.Status != InvoiceStatus.Void);
    }
}
