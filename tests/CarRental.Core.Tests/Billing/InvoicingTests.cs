using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Handovers;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Billing;

// Fixture settings: tax 14 %, driver 200/day, grace 60, cancellation 10 % after a 48 h free window, taxable.
// One database and one fake clock for the class; tests run one at a time and compute dates from the clock.
public class InvoicingTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public InvoicingTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    [Fact]
    public void Invoice_numbers_use_the_local_year_and_a_six_digit_counter() =>
        Assert.Equal("INV-2026-000123", InvoiceNumbers.Format(2026, 123));

    [Fact]
    public void Tax_is_rounded_once_over_the_taxable_lines()
    {
        var invoice = new Invoice
        {
            TaxPercent = 14m,
            Lines =
            [
                new InvoiceLine { Amount = 333.33m, IsTaxable = true },
                new InvoiceLine { Amount = 0.005m, IsTaxable = true },
                new InvoiceLine { Amount = 100m, IsTaxable = false },
            ],
        };

        Invoicing.Recalculate(invoice, []);

        // 333.335 × 14 % = 46.6669 → 46.67, once (per line it would be 46.67 + 0.00).
        Assert.Equal((433.335m, 46.67m, 480.005m), (invoice.Subtotal, invoice.TaxAmount, invoice.Total));
        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
    }

    [Fact]
    public void Paid_status_follows_the_payments_of_the_invoice()
    {
        var invoice = new Invoice { Id = 7, TaxPercent = 0m, Lines = [new InvoiceLine { Amount = 1000m, IsTaxable = true }] };
        Payment Pay(PaymentKind kind, decimal amount, PaymentStatus status = PaymentStatus.Succeeded) =>
            new() { InvoiceId = 7, Kind = kind, Amount = amount, Status = status };

        Invoicing.Recalculate(invoice, [Pay(PaymentKind.Payment, 400m), Pay(PaymentKind.Payment, 900m, PaymentStatus.Failed)]);
        Assert.Equal(InvoiceStatus.PartiallyPaid, invoice.Status);

        Invoicing.Recalculate(invoice, [Pay(PaymentKind.Payment, 700m), Pay(PaymentKind.DepositApplied, 300m)]);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);

        Invoicing.Recalculate(invoice, [Pay(PaymentKind.Payment, 1000m), Pay(PaymentKind.Refund, 1000m)]);
        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
    }

    [Fact]
    public async Task Confirmation_issues_the_rental_invoice_with_snapshots_and_allocates_earlier_payments()
    {
        await _data.UpdateSettingsAsync(s => { s.CompanyNameEn = "Acme Rentals"; s.TaxRegistrationNumber = "123-456-789"; });
        var customer = await _data.LicensedCustomerAsync();
        var created = await _data.Bookings().CreateAsync(Request(await _data.CarAsync(dailyPrice: 1000m), customer, 3, days: 2, withDriver: true));
        var id = created.Value.Id;
        Assert.Empty(await InvoicesAsync(id)); // Pending: no invoice yet (D39)

        var early = await AddPaymentAsync(id, 500m, invoiceId: null); // e.g. paid before confirmation
        await _data.UpdateSettingsAsync(s => s.CompanyNameEn = "Renamed later");
        Assert.True((await Confirm(id)).IsSuccess);
        await _data.UpdateSettingsAsync(s => { s.CompanyNameEn = null; s.TaxRegistrationNumber = null; });

        var invoice = (await InvoicesAsync(id)).Single();
        Assert.Matches(@"^INV-\d{4}-\d{6}$", invoice.Number);
        Assert.Equal((InvoiceType.Rental, InvoiceStatus.PartiallyPaid), (invoice.Type, invoice.Status));
        Assert.Equal(("Licensed Renter", "Renamed later", "123-456-789"), (invoice.CustomerName, invoice.CompanyNameEn, invoice.TaxRegistrationNumber));
        Assert.NotNull(invoice.CustomerNationalId);
        Assert.Equal(
            [(InvoiceLineKind.Rental, 2, 1000m, true), (InvoiceLineKind.Driver, 2, 200m, true)],
            invoice.Lines.OrderBy(l => l.SortOrder).Select(l => (l.Kind, l.Quantity, l.UnitPrice, l.IsTaxable)));

        // Same amounts as the booking at confirmation; the deposit is never on it (D40).
        var booking = await _data.LoadAsync(id);
        Assert.Equal((booking.Subtotal, booking.TaxAmount, booking.TotalAmount), (invoice.Subtotal, invoice.TaxAmount, invoice.Total));
        Assert.Equal((2400m, 336m, 2736m), (invoice.Subtotal, invoice.TaxAmount, invoice.Total));
        Assert.Equal(invoice.Id, (await PaymentAsync(early)).InvoiceId);
    }

    [Fact]
    public async Task Confirm_now_issues_the_invoice_with_the_booking()
    {
        var id = await ConfirmedNowAsync(await _data.CarAsync(dailyPrice: 800m), 3);

        var invoice = (await InvoicesAsync(id)).Single();
        Assert.Equal((InvoiceType.Rental, InvoiceStatus.Issued, 800m), (invoice.Type, invoice.Status, invoice.Subtotal));
    }

    [Fact]
    public async Task Extension_adds_the_extra_days_at_the_saved_prices_and_recalculates_tax()
    {
        var car = await _data.CarAsync(dailyPrice: 1000m);
        var id = await ConfirmedNowAsync(car, 3, withDriver: true);
        await using (var db = await _data.DbAsync())
        {
            (await db.Cars.SingleAsync(c => c.Id == car)).DailyPrice = 5000m; // later price changes do not count (D28)
            await db.SaveChangesAsync();
        }

        var booking = await _data.LoadAsync(id);
        var newReturn = _data.Clock.ToLocal(booking.ReturnDate).DateTime.AddDays(2);
        Assert.True((await _data.Bookings().ExtendAsync(id, newReturn, await _data.VersionAsync(id))).IsSuccess);

        var invoice = (await InvoicesAsync(id)).Single();
        Assert.Equal(
            [(InvoiceLineKind.Rental, 1, 1000m), (InvoiceLineKind.Driver, 1, 200m), (InvoiceLineKind.Extension, 2, 1000m), (InvoiceLineKind.DriverExtension, 2, 200m)],
            invoice.Lines.OrderBy(l => l.SortOrder).Select(l => (l.Kind, l.Quantity, l.UnitPrice)));
        Assert.Equal((3600m, 504m, 4104m), (invoice.Subtotal, invoice.TaxAmount, invoice.Total));
    }

    [Fact]
    public async Task Return_adds_the_late_fee_and_extra_charges_and_tax_covers_only_taxable_lines()
    {
        await _data.UpdateSettingsAsync(s => s.LateFeePerHour = 50m);
        try
        {
            var id = await ConfirmedNowAsync(await _data.CarAsync(dailyPrice: 1000m), 1);
            var booking = await _data.LoadAsync(id);
            _core.Time.Advance(booking.PickupDate - Now);
            Assert.True((await _data.Bookings().PickupAsync(id, new HandoverPickupDto { Odometer = 10 }, await _data.VersionAsync(id))).IsSuccess);

            _core.Time.Advance(booking.ReturnDate.AddHours(3) - Now); // 3 hours late, beyond the 60 grace minutes
            var dto = new HandoverReturnDto
            {
                Odometer = 200,
                ExtraCharges =
                [
                    new ExtraChargeDto { Description = " Broken mirror ", Amount = 350m, IsTaxable = true },
                    new ExtraChargeDto { Description = "Traffic fine", Amount = 150m, IsTaxable = false },
                ],
            };
            Assert.True((await Return(id, dto)).IsSuccess);

            var invoice = (await InvoicesAsync(id)).Single();
            Assert.Equal(
                [(InvoiceLineKind.Rental, (string?)null, 1000m, true), (InvoiceLineKind.LateFee, (string?)null, 150m, true),
                 (InvoiceLineKind.Extra, "Broken mirror", 350m, true), (InvoiceLineKind.Extra, "Traffic fine", 150m, false)],
                invoice.Lines.OrderBy(l => l.SortOrder).Select(l => (l.Kind, l.Description, l.Amount, l.IsTaxable)));
            // Tax: 14 % of 1000 + 150 + 350 = 210; it no longer equals the booking's tax (140).
            Assert.Equal((1650m, 210m, 1860m), (invoice.Subtotal, invoice.TaxAmount, invoice.Total));
            Assert.Equal(140m, (await _data.LoadAsync(id)).TaxAmount);
        }
        finally
        {
            await _data.UpdateSettingsAsync(s => s.LateFeePerHour = 0m);
        }
    }

    [Fact]
    public async Task Return_rejects_invalid_extra_charges_and_changes_nothing()
    {
        var id = await ConfirmedNowAsync(await _data.CarAsync(), 1);
        var booking = await _data.LoadAsync(id);
        _core.Time.Advance(booking.PickupDate - Now);
        Assert.True((await _data.Bookings().PickupAsync(id, new HandoverPickupDto { Odometer = 10 }, await _data.VersionAsync(id))).IsSuccess);

        var result = await Return(id, new HandoverReturnDto
        {
            Odometer = 20,
            ExtraCharges =
            [
                new ExtraChargeDto { Description = "  ", Amount = 10m },
                new ExtraChargeDto { Description = "Cleaning", Amount = 0m },
                new ExtraChargeDto { Description = "Cleaning", Amount = 10.005m },
            ],
        });

        Assert.Equal(
            [(BillingErrors.ExtraDescriptionRequired, "ExtraCharges[0]"), (BillingErrors.ExtraAmountInvalid, "ExtraCharges[1]"), (BillingErrors.ExtraAmountInvalid, "ExtraCharges[2]")],
            result.Errors.Select(e => (e.Code, e.Field)));
        Assert.Equal(BookingStatus.PickedUp, (await _data.LoadAsync(id)).Status);
        Assert.Single((await InvoicesAsync(id)).Single().Lines);

        var tooMany = Enumerable.Range(0, ExtraChargeDto.MaxPerReturn + 1).Select(_ => new ExtraChargeDto { Description = "x", Amount = 1m }).ToList();
        Assert.Equal(BillingErrors.TooManyExtras, (await Return(id, new HandoverReturnDto { Odometer = 20, ExtraCharges = tooMany })).Errors.Single().Code);
    }

    [Fact]
    public async Task Late_cancellation_voids_the_rental_invoice_and_bills_the_fee_from_paid_amounts()
    {
        // Pickup in 1 day: inside the 48 h window, so the 10 % fee applies (subtotal 1000 → 100 + 14 tax).
        var id = await ConfirmedNowAsync(await _data.CarAsync(dailyPrice: 1000m), 1);
        var rental = (await InvoicesAsync(id)).Single();
        var paid = await AddPaymentAsync(id, 300m, rental.Id);

        Assert.True((await _data.Bookings().CancelAsync(id, "Changed plans", await _data.VersionAsync(id))).IsSuccess);

        var invoices = await InvoicesAsync(id);
        var voided = invoices.Single(i => i.Id == rental.Id);
        Assert.Equal((InvoiceStatus.Void, InvoiceVoidCause.Cancellation), (voided.Status, voided.VoidCause));
        Assert.NotNull(voided.VoidedAt);

        var fee = invoices.Single(i => i.Type == InvoiceType.CancellationFee);
        Assert.Equal((InvoiceLineKind.CancellationFee, 100m, true), (fee.Lines.Single().Kind, fee.Lines.Single().Amount, fee.Lines.Single().IsTaxable));
        var booking = await _data.LoadAsync(id);
        Assert.Equal((booking.CancellationFeeAmount, booking.CancellationFeeTax), (fee.Subtotal, fee.TaxAmount));
        Assert.Equal((114m, InvoiceStatus.Paid), (fee.Total, fee.Status));
        Assert.Equal(fee.Id, (await PaymentAsync(paid)).InvoiceId);
        Assert.Equal((114m, 186m), (booking.CancellationTakenFromPaid, booking.CancellationRefund));
    }

    [Fact]
    public async Task Fee_not_taxable_by_the_saved_policy_has_no_tax_line_and_unpaid_fee_stays_issued()
    {
        await _data.UpdateSettingsAsync(s => s.CancellationFeeTaxable = false);
        int id;
        try
        {
            id = await ConfirmedNowAsync(await _data.CarAsync(dailyPrice: 1000m), 1);
        }
        finally
        {
            await _data.UpdateSettingsAsync(s => s.CancellationFeeTaxable = true);
        }

        Assert.True((await _data.Bookings().CancelAsync(id, "No longer needed", await _data.VersionAsync(id))).IsSuccess);

        var fee = (await InvoicesAsync(id)).Single(i => i.Type == InvoiceType.CancellationFee);
        Assert.False(fee.Lines.Single().IsTaxable);
        Assert.Equal((100m, 0m, 100m, InvoiceStatus.Issued), (fee.Subtotal, fee.TaxAmount, fee.Total, fee.Status));
        var booking = await _data.LoadAsync(id);
        Assert.Equal((0m, 0m), (booking.CancellationTakenFromPaid, booking.CancellationRefund));
    }

    [Fact]
    public async Task Free_cancellation_voids_the_invoice_issues_no_fee_invoice_and_refunds_everything()
    {
        var id = await ConfirmedNowAsync(await _data.CarAsync(), 5); // outside the 48 h window
        var rental = (await InvoicesAsync(id)).Single();
        var paid = await AddPaymentAsync(id, 400m, rental.Id);

        Assert.True((await _data.Bookings().CancelAsync(id, "Changed plans", await _data.VersionAsync(id))).IsSuccess);

        Assert.Equal(InvoiceStatus.Void, (await InvoicesAsync(id)).Single().Status);
        Assert.Null((await PaymentAsync(paid)).InvoiceId); // back on the booking as credit
        var booking = await _data.LoadAsync(id);
        Assert.Equal((0m, 400m), (booking.CancellationTakenFromPaid, booking.CancellationRefund));
    }

    [Fact]
    public async Task Cancelling_a_paid_pending_booking_refunds_everything()
    {
        var created = await _data.Bookings().CreateAsync(Request(await _data.CarAsync(), await _data.LicensedCustomerAsync(), 1, days: 1));
        var id = created.Value.Id;
        await AddPaymentAsync(id, 250m, invoiceId: null);

        Assert.True((await _data.Bookings().CancelAsync(id, "Rejected", await _data.VersionAsync(id))).IsSuccess);

        Assert.Empty(await InvoicesAsync(id));
        var booking = await _data.LoadAsync(id);
        Assert.Equal((0m, 0m, 250m), (booking.CancellationFeeAmount, booking.CancellationTakenFromPaid, booking.CancellationRefund));
    }

    [Fact]
    public async Task No_show_voids_the_rental_invoice_and_bills_the_fee()
    {
        var id = await ConfirmedNowAsync(await _data.CarAsync(dailyPrice: 1000m), 1);
        var rental = (await InvoicesAsync(id)).Single();
        _core.Time.Advance((await _data.LoadAsync(id)).PickupDate.AddMinutes(61) - Now);

        Assert.True((await _data.Bookings().MarkNoShowAsync(id, "Did not come", await _data.VersionAsync(id))).IsSuccess);

        var invoices = await InvoicesAsync(id);
        Assert.Equal((InvoiceStatus.Void, InvoiceVoidCause.NoShow), (invoices.Single(i => i.Id == rental.Id).Status, invoices.Single(i => i.Id == rental.Id).VoidCause));
        var fee = invoices.Single(i => i.Type == InvoiceType.CancellationFee);
        Assert.Equal((100m, 14m, InvoiceStatus.Issued), (fee.Subtotal, fee.TaxAmount, fee.Status));
    }

    [Fact]
    public async Task Expiry_voids_the_invoice_and_re_confirmation_issues_a_new_one_with_the_payments()
    {
        await _data.UpdateSettingsAsync(s => { s.OnlinePaymentTiming = OnlinePaymentTiming.AfterConfirmation; s.ConfirmedPaymentDueHours = 24; });
        try
        {
            var id = await ConfirmedNowAsync(await _data.CarAsync(), 5);
            var first = (await InvoicesAsync(id)).Single();
            var partial = await AddPaymentAsync(id, 100m, first.Id); // not the required amount
            Assert.NotNull((await _data.LoadAsync(id)).ExpiresAt);

            _core.Time.Advance(TimeSpan.FromHours(25));
            Assert.True(await _data.Bookings().ExpireDueAsync() >= 1);
            Assert.Equal(BookingStatus.Expired, (await _data.LoadAsync(id)).Status);

            var voided = (await InvoicesAsync(id)).Single();
            Assert.Equal((InvoiceStatus.Void, InvoiceVoidCause.Expiry), (voided.Status, voided.VoidCause));
            Assert.Null((await PaymentAsync(partial)).InvoiceId);

            Assert.True((await Confirm(id)).IsSuccess); // staff Expired → Confirmed (D45)
            var invoices = await InvoicesAsync(id);
            var second = invoices.Single(i => i.Status != InvoiceStatus.Void);
            Assert.NotEqual(first.Number, second.Number);
            Assert.Equal(InvoiceStatus.PartiallyPaid, second.Status);
            Assert.Equal(second.Id, (await PaymentAsync(partial)).InvoiceId);
        }
        finally
        {
            await _data.UpdateSettingsAsync(s => { s.OnlinePaymentTiming = OnlinePaymentTiming.None; s.ConfirmedPaymentDueHours = 24; });
        }
    }

    [Fact]
    public async Task Reassign_with_a_new_price_replaces_the_invoice_and_keeping_the_price_keeps_it()
    {
        var id = await ConfirmedNowAsync(await _data.CarAsync(dailyPrice: 1000m), 3);
        var first = (await InvoicesAsync(id)).Single();
        var paid = await AddPaymentAsync(id, 1140m, first.Id);

        Assert.True((await _data.Bookings().ReassignAsync(id, await _data.CarAsync(dailyPrice: 900m), recalculatePrice: false, await _data.VersionAsync(id))).IsSuccess);
        Assert.Equal(first.Id, (await InvoicesAsync(id)).Single().Id);

        Assert.True((await _data.Bookings().ReassignAsync(id, await _data.CarAsync(dailyPrice: 1200m), recalculatePrice: true, await _data.VersionAsync(id))).IsSuccess);
        var invoices = await InvoicesAsync(id);
        Assert.Equal((InvoiceStatus.Void, InvoiceVoidCause.Reassign), (invoices.Single(i => i.Id == first.Id).Status, invoices.Single(i => i.Id == first.Id).VoidCause));
        var second = invoices.Single(i => i.Status != InvoiceStatus.Void);
        Assert.Equal((1200m, 168m, 1368m, InvoiceStatus.PartiallyPaid), (second.Subtotal, second.TaxAmount, second.Total, second.Status));
        Assert.Equal(second.Id, (await PaymentAsync(paid)).InvoiceId);
    }

    // ---------- helpers ----------

    private BookingRequestDto Request(int car, int customer, int daysFromToday, int days, bool withDriver = false, bool confirmNow = false) => new()
    {
        CarId = car,
        CustomerId = customer,
        PickupLocal = _data.LocalAt(daysFromToday, 10),
        ReturnLocal = _data.LocalAt(daysFromToday + days, 10),
        WithDriver = withDriver,
        ConfirmNow = confirmNow,
    };

    /// <summary>A one-day booking confirmed at creation by staff, picked up in <paramref name="daysFromToday"/> days.</summary>
    private async Task<int> ConfirmedNowAsync(int car, int daysFromToday, bool withDriver = false)
    {
        var result = await _data.Bookings().CreateAsync(Request(car, await _data.LicensedCustomerAsync(), daysFromToday, 1, withDriver, confirmNow: true));
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(e => e.Code)));
        return result.Value.Id;
    }

    private async Task<Result> Confirm(int id) => await _data.Bookings().ConfirmAsync(id, await _data.VersionAsync(id));

    private async Task<Result> Return(int id, HandoverReturnDto dto) => await _data.Bookings().ReturnAsync(id, dto, await _data.VersionAsync(id));

    /// <summary>A succeeded cash payment row, as the payment screens (phase 2) will write it.</summary>
    private async Task<int> AddPaymentAsync(int bookingId, decimal amount, int? invoiceId)
    {
        await using var db = await _data.DbAsync();
        var payment = new Payment
        {
            BookingId = bookingId,
            InvoiceId = invoiceId,
            Amount = amount,
            Method = PaymentMethod.Cash,
            Kind = PaymentKind.Payment,
            PaidAt = Now,
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync();
        return payment.Id;
    }

    private async Task<Payment> PaymentAsync(int id)
    {
        await using var db = await _data.DbAsync();
        return await db.Payments.AsNoTracking().SingleAsync(p => p.Id == id);
    }

    private async Task<List<Invoice>> InvoicesAsync(int bookingId)
    {
        await using var db = await _data.DbAsync();
        return await db.Invoices.AsNoTracking().Include(i => i.Lines).Where(i => i.BookingId == bookingId).OrderBy(i => i.Id).ToListAsync();
    }
}
