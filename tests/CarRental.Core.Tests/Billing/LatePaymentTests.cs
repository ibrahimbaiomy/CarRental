using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Billing;

// D45: a payment after the deadline is verified with the gateway, re-runs the confirm rules (lead time included)
// and gets the result paying on time would have given; anything that cannot be accepted is flagged NeedsRefund,
// operations are told, and an Online refund clears it. Bookings are 1000 + 14 % = 1140. Tests run one at a time.
public class LatePaymentTests : IClassFixture<BookingFixture>, IAsyncLifetime
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;
    private readonly OnlinePaymentKit _kit;

    public LatePaymentTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _kit = new OnlinePaymentKit(fixture);
    }

    public Task InitializeAsync() => _data.SetOpsEmailsAsync("ops@test.local");

    public Task DisposeAsync() => _kit.ResetAsync();

    [Fact]
    public async Task A_confirmed_booking_paid_after_its_deadline_is_confirmed_again_before_or_after_the_expiry_job()
    {
        await _kit.SettingsAsync(OnlinePaymentTiming.AfterConfirmation);
        var (customerId, userId) = await _kit.RenterAsync();
        var notExpiredYet = await _kit.ConfirmedAsync(customerId, days: 5);
        var expired = await _kit.ConfirmedAsync(customerId, days: 5);
        var first = await _kit.StartAsync(userId, notExpiredYet);
        var second = await _kit.StartAsync(userId, expired);

        _core.Time.Advance(TimeSpan.FromHours(25));
        await _data.Bookings().ExpireDueAsync(); // both lapsed; the job marks them Expired and voids their invoices
        await using (var db = await _data.DbAsync())
        {
            // Pretend the job had not reached the first one yet: Confirmed with a passed deadline.
            var b = await db.Bookings.SingleAsync(x => x.Id == notExpiredYet);
            b.Status = BookingStatus.Confirmed;
            b.ExpiredFromStatus = null;
            var voided = await db.Invoices.SingleAsync(i => i.BookingId == notExpiredYet);
            voided.Status = InvoiceStatus.Issued;
            voided.VoidCause = null;
            await db.SaveChangesAsync();
        }

        Assert.Equal(WebhookOutcome.Confirmed, await _kit.WebhookAsync(_kit.Transaction(first)));
        Assert.Equal(WebhookOutcome.Confirmed, await _kit.WebhookAsync(_kit.Transaction(second)));

        foreach (var id in new[] { notExpiredYet, expired })
        {
            var booking = await _data.LoadAsync(id);
            Assert.Equal((BookingStatus.Confirmed, (DateTimeOffset?)null, (BookingStatus?)null), (booking.Status, booking.ExpiresAt, booking.ExpiredFromStatus));
            Assert.Equal((1140m, 0m), ((await _kit.MoneyAsync(id)).NetPaid, (await _kit.MoneyAsync(id)).BalanceDue));
        }

        // The invoice voided on expiry stays void; confirmation issued a new one, which took the payment.
        await using var check = await _data.DbAsync();
        var invoices = await check.Invoices.Where(i => i.BookingId == expired).OrderBy(i => i.Id).ToListAsync();
        Assert.Equal([InvoiceStatus.Void, InvoiceStatus.Paid], invoices.Select(i => i.Status));
        Assert.Equal(invoices[1].Id, (await _kit.PaymentAsync(second.Reference)).InvoiceId);
    }

    [Fact]
    public async Task A_request_paid_after_it_expired_returns_to_paid_pending_or_is_confirmed_with_automatic_confirmation()
    {
        await _kit.SettingsAsync(OnlinePaymentTiming.BeforeConfirmation);
        var (_, userId) = await _kit.RenterAsync();
        var manual = await _kit.RequestAsync(userId);
        var manualSession = await _kit.StartAsync(userId, manual);
        var auto = await _kit.RequestAsync(userId);
        var autoSession = await _kit.StartAsync(userId, auto);

        _core.Time.Advance(TimeSpan.FromMinutes(31));
        await _data.Bookings().ExpireDueAsync();
        Assert.Equal(BookingStatus.Expired, (await _data.LoadAsync(manual)).Status);

        Assert.Equal(WebhookOutcome.Accepted, await _kit.WebhookAsync(_kit.Transaction(manualSession)));
        var paidPending = await _data.LoadAsync(manual);
        Assert.Equal((BookingStatus.Pending, (DateTimeOffset?)null, (BookingStatus?)null), (paidPending.Status, paidPending.ExpiresAt, paidPending.ExpiredFromStatus));
        Assert.Equal(1140m, (await _kit.MoneyAsync(manual)).NetPaid);
        Assert.True(await NotifiedAsync(manual, NotificationTemplateKeys.BookingPaidAwaitingConfirmation));
        Assert.True(await LinksToBookingsAsync(manual, NotificationTemplateKeys.BookingPaidAwaitingConfirmation));

        await _kit.SettingsAsync(OnlinePaymentTiming.BeforeConfirmation, mode: ConfirmationMode.AutoOnPayment);
        Assert.Equal(WebhookOutcome.Confirmed, await _kit.WebhookAsync(_kit.Transaction(autoSession)));
        Assert.Equal(BookingStatus.Confirmed, (await _data.LoadAsync(auto)).Status);
    }

    [Fact]
    public async Task A_late_payment_for_a_car_taken_meanwhile_needs_a_refund_and_an_online_refund_clears_it()
    {
        await _kit.SettingsAsync(OnlinePaymentTiming.AfterConfirmation);
        var (customerId, userId) = await _kit.RenterAsync();
        var carId = await _data.CarAsync(1000m);
        var id = await _kit.ConfirmedAsync(customerId, days: 5, carId: carId);
        var session = await _kit.StartAsync(userId, id);

        _core.Time.Advance(TimeSpan.FromHours(25));
        await _data.Bookings().ExpireDueAsync();
        await _kit.ConfirmedAsync(await _data.LicensedCustomerAsync(), days: 4, carId: carId); // the freed car is booked again

        Assert.Equal(WebhookOutcome.NeedsRefund, await _kit.WebhookAsync(_kit.Transaction(session)));

        var payment = await _kit.PaymentAsync(session.Reference);
        Assert.Equal((PaymentStatus.Succeeded, true, (int?)null, "Late"), (payment.Status, payment.NeedsRefund, payment.InvoiceId, payment.Notes));
        Assert.Equal(BookingStatus.Expired, (await _data.LoadAsync(id)).Status);
        var money = await _kit.MoneyAsync(id);
        Assert.Equal((0m, 0m, 1140m), (money.NetPaid, money.RefundDue, money.OnlineToRefund));
        Assert.True(await NotifiedAsync(id, NotificationTemplateKeys.PaymentNeedsRefund));
        Assert.True(await LinksToBookingsAsync(id, NotificationTemplateKeys.PaymentNeedsRefund));
        Assert.False(await NotifiedAsync(id, NotificationTemplateKeys.PaymentReceived)); // money not accepted: no receipt

        // Cash cannot clear online money; an Online refund of it does, and nothing else changes.
        _data.ActAsStaff(AppRoles.Accountant);
        Assert.Equal(BillingErrors.NothingToRefund, (await _kit.Billing().RecordRefundAsync(id, new RefundRecordDto { Amount = 1140m, Method = PaymentMethod.Cash }, await _data.VersionAsync(id))).Errors.Single().Code);
        Assert.Equal(BillingErrors.AmountAboveRefundable, (await _kit.Billing().RecordRefundAsync(id, new RefundRecordDto { Amount = 500m, Method = PaymentMethod.Online }, await _data.VersionAsync(id))).Errors.Single().Code);
        Assert.True((await _kit.Billing().RecordRefundAsync(id, new RefundRecordDto { Amount = 1140m, Method = PaymentMethod.Online, Notes = "Gateway refund 77" }, await _data.VersionAsync(id))).IsSuccess);

        payment = await _kit.PaymentAsync(session.Reference);
        Assert.Equal((PaymentStatus.Refunded, false, "Late — Gateway refund 77"), (payment.Status, payment.NeedsRefund, payment.Notes));
        money = await _kit.MoneyAsync(id);
        Assert.Equal((0m, 0m, 0m), (money.NetPaid, money.RefundDue, money.OnlineToRefund));
        await using var db = await _data.DbAsync();
        Assert.False(await db.Payments.AnyAsync(p => p.BookingId == id && p.Kind == PaymentKind.Refund));
    }

    [Fact]
    public async Task A_late_payment_too_close_to_pickup_needs_a_refund()
    {
        await _kit.SettingsAsync(OnlinePaymentTiming.AfterConfirmation);
        var (customerId, userId) = await _kit.RenterAsync();
        var id = await _kit.ConfirmedAsync(customerId, days: 2);
        var session = await _kit.StartAsync(userId, id);

        // An hour before pickup: the deadline passed and the lead time (120 minutes) is no longer met.
        var pickup = (await _data.LoadAsync(id)).PickupDate;
        _core.Time.Advance(pickup.AddHours(-1) - _core.Time.GetUtcNow());

        Assert.Equal(WebhookOutcome.NeedsRefund, await _kit.WebhookAsync(_kit.Transaction(session)));
        Assert.True((await _kit.PaymentAsync(session.Reference)).NeedsRefund);
        Assert.Equal(BookingStatus.Confirmed, (await _data.LoadAsync(id)).Status); // left for the expiry job
    }

    [Fact]
    public async Task Another_amount_or_currency_a_closed_booking_or_a_booking_paid_meanwhile_needs_a_refund()
    {
        await _kit.SettingsAsync(OnlinePaymentTiming.AfterConfirmation);
        var (customerId, userId) = await _kit.RenterAsync();

        var cheaper = await _kit.ConfirmedAsync(customerId);
        var cheaperSession = await _kit.StartAsync(userId, cheaper);
        Assert.Equal(WebhookOutcome.NeedsRefund, await _kit.WebhookAsync(_kit.Transaction(cheaperSession, amount: 1000m)));
        Assert.Equal((1000m, "AmountOrCurrency"), ((await _kit.PaymentAsync(cheaperSession.Reference)).Amount, (await _kit.PaymentAsync(cheaperSession.Reference)).Notes));
        Assert.NotNull((await _data.LoadAsync(cheaper)).ExpiresAt); // still awaiting its payment

        var dollars = await _kit.ConfirmedAsync(customerId);
        var dollarSession = await _kit.StartAsync(userId, dollars);
        Assert.Equal(WebhookOutcome.NeedsRefund, await _kit.WebhookAsync(_kit.Transaction(dollarSession, currency: "USD")));
        Assert.Equal("AmountOrCurrency (USD)", (await _kit.PaymentAsync(dollarSession.Reference)).Notes);

        var cancelled = await _kit.ConfirmedAsync(customerId);
        var cancelledSession = await _kit.StartAsync(userId, cancelled);
        _data.ActAsStaff();
        Assert.True((await _data.Bookings().CancelAsync(cancelled, "renter called", await _data.VersionAsync(cancelled))).IsSuccess);
        Assert.Equal(WebhookOutcome.NeedsRefund, await _kit.WebhookAsync(_kit.Transaction(cancelledSession)));
        Assert.Equal("NotAwaitingPayment", (await _kit.PaymentAsync(cancelledSession.Reference)).Notes);

        var cash = await _kit.ConfirmedAsync(customerId);
        var cashSession = await _kit.StartAsync(userId, cash);
        _data.ActAsStaff();
        Assert.True((await _kit.Billing().RecordPaymentAsync(cash, new PaymentRecordDto { Amount = 1140m }, await _data.VersionAsync(cash))).IsSuccess);
        Assert.Equal(WebhookOutcome.NeedsRefund, await _kit.WebhookAsync(_kit.Transaction(cashSession)));
        var money = await _kit.MoneyAsync(cash);
        Assert.Equal((1140m, 0m, 1140m), (money.NetPaid, money.RefundDue, money.OnlineToRefund));
    }

    [Fact]
    public async Task A_second_payment_for_a_session_that_already_ended_is_kept_apart_for_a_refund()
    {
        await _kit.SettingsAsync(OnlinePaymentTiming.AfterConfirmation);
        var (customerId, userId) = await _kit.RenterAsync();
        var id = await _kit.ConfirmedAsync(customerId);
        var session = await _kit.StartAsync(userId, id);

        Assert.Equal(WebhookOutcome.Accepted, await _kit.WebhookAsync(_kit.Transaction(session)));
        var again = _kit.Transaction(session);
        Assert.Equal(WebhookOutcome.NeedsRefund, await _kit.WebhookAsync(again));
        Assert.Equal(WebhookOutcome.Duplicate, await _kit.WebhookAsync(again));
        Assert.Equal(WebhookOutcome.Ignored, await _kit.WebhookAsync(_kit.Transaction(session, GatewayTransactionStatus.Failed)));

        var money = await _kit.MoneyAsync(id);
        Assert.Equal((1140m, 0m, 1140m), (money.NetPaid, money.BalanceDue, money.OnlineToRefund));
        await using var db = await _data.DbAsync();
        var extra = await db.Payments.SingleAsync(p => p.GatewayTransactionId == again);
        Assert.Equal((true, (Guid?)null, PaymentMethod.Online), (extra.NeedsRefund, extra.GatewayReference, extra.Method));
    }

    /// <summary>Every operations row of the key carries the "Open bookings" button (D57).</summary>
    private async Task<bool> LinksToBookingsAsync(int bookingId, string templateKey)
    {
        await using var db = await _data.DbAsync();
        var bodies = await db.Notifications.Where(n => n.RelatedEntityId == bookingId && n.TemplateKey == templateKey).Select(n => n.Body).ToListAsync();
        return bodies.Count > 0 && bodies.All(b => b.Contains($"href=\"{TestAccountLinkBuilder.BaseUrl}admin/bookings\""));
    }

    private async Task<bool> NotifiedAsync(int bookingId, string templateKey)
    {
        await using var db = await _data.DbAsync();
        return await db.Notifications.AnyAsync(n => n.RelatedEntityId == bookingId && n.TemplateKey == templateKey);
    }
}
