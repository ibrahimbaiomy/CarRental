using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Billing;

// The webhook on time (D23, D34, D50, D51): verified with the gateway, applied once, auto-confirm per the
// settings. Bookings are 1000 + 14 % = 1140. Tests run one at a time.
public class PaymentWebhookTests : IClassFixture<BookingFixture>, IAsyncLifetime
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;
    private readonly OnlinePaymentKit _kit;

    public PaymentWebhookTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _kit = new OnlinePaymentKit(fixture);
    }

    public async Task InitializeAsync() => await _data.SetOpsEmailsAsync("ops@test.local");

    public Task DisposeAsync() => _kit.ResetAsync();

    [Fact]
    public async Task A_paid_advance_after_confirmation_counts_on_the_invoice_and_clears_the_deadline()
    {
        await _kit.SettingsAsync(OnlinePaymentTiming.AfterConfirmation, OnlinePaymentAmount.Advance, 30m);
        var (customerId, userId) = await _kit.RenterAsync();
        var id = await _kit.ConfirmedAsync(customerId);
        var session = await _kit.StartAsync(userId, id);

        Assert.Equal(WebhookOutcome.Accepted, await _kit.WebhookAsync(_kit.Transaction(session)));

        var payment = await _kit.PaymentAsync(session.Reference);
        Assert.Equal((PaymentStatus.Succeeded, 342m, false), (payment.Status, payment.Amount, payment.NeedsRefund));
        Assert.NotNull(payment.GatewayTransactionId);
        Assert.Null((await _data.LoadAsync(id)).ExpiresAt);
        var money = await _kit.MoneyAsync(id);
        Assert.Equal((342m, 798m), (money.NetPaid, money.BalanceDue));
        await using var db = await _data.DbAsync();
        Assert.Equal(InvoiceStatus.PartiallyPaid, (await db.Invoices.SingleAsync(i => i.Id == payment.InvoiceId)).Status);

        // The renter gets a receipt for the accepted online payment (Instructions §7).
        var receipt = await db.Notifications.SingleAsync(n => n.RelatedEntityId == id && n.TemplateKey == NotificationTemplateKeys.PaymentReceived);
        Assert.Contains("342.00", receipt.Body); // Western digits in both languages (D21)
    }

    [Fact]
    public async Task A_failed_payment_changes_nothing_and_the_renter_can_try_again()
    {
        await _kit.SettingsAsync(OnlinePaymentTiming.AfterConfirmation);
        var (customerId, userId) = await _kit.RenterAsync();
        var id = await _kit.ConfirmedAsync(customerId);
        var session = await _kit.StartAsync(userId, id);

        Assert.Equal(WebhookOutcome.Failed, await _kit.WebhookAsync(_kit.Transaction(session, GatewayTransactionStatus.Failed)));

        Assert.Equal(PaymentStatus.Failed, (await _kit.PaymentAsync(session.Reference)).Status);
        Assert.NotNull((await _data.LoadAsync(id)).ExpiresAt);
        Assert.Equal(0m, (await _kit.MoneyAsync(id)).NetPaid);
        await using (var db = await _data.DbAsync())
        {
            Assert.False(await db.Notifications.AnyAsync(n => n.RelatedEntityId == id && n.TemplateKey == NotificationTemplateKeys.PaymentReceived));
        }

        var again = await _kit.StartAsync(userId, id);
        Assert.Equal(WebhookOutcome.Accepted, await _kit.WebhookAsync(_kit.Transaction(again)));
        Assert.Equal(0m, (await _kit.MoneyAsync(id)).BalanceDue);
    }

    [Fact]
    public async Task A_repeated_webhook_is_applied_once_also_when_deliveries_race()
    {
        await _kit.SettingsAsync(OnlinePaymentTiming.AfterConfirmation);
        var (customerId, userId) = await _kit.RenterAsync();

        var first = await _kit.ConfirmedAsync(customerId);
        var transaction = _kit.Transaction(await _kit.StartAsync(userId, first));
        Assert.Equal(WebhookOutcome.Accepted, await _kit.WebhookAsync(transaction));
        Assert.Equal(WebhookOutcome.Duplicate, await _kit.WebhookAsync(transaction));
        Assert.Equal(1140m, (await _kit.MoneyAsync(first)).NetPaid);

        var second = await _kit.ConfirmedAsync(customerId);
        var raced = _kit.Transaction(await _kit.StartAsync(userId, second));
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => _kit.WebhookAsync(raced))));
        Assert.Single(outcomes, o => o == WebhookOutcome.Accepted);
        Assert.All(outcomes.Where(o => o != WebhookOutcome.Accepted), o => Assert.Equal(WebhookOutcome.Duplicate, o));
        Assert.Equal(1140m, (await _kit.MoneyAsync(second)).NetPaid);
    }

    [Fact]
    public async Task With_automatic_confirmation_a_paid_request_is_confirmed_and_its_invoice_is_paid()
    {
        await _kit.SettingsAsync(OnlinePaymentTiming.BeforeConfirmation, mode: ConfirmationMode.AutoOnPayment);
        var (_, userId) = await _kit.RenterAsync();
        var id = await _kit.RequestAsync(userId);
        var session = await _kit.StartAsync(userId, id);
        Assert.Equal(1140m, session.Amount);

        Assert.Equal(WebhookOutcome.Confirmed, await _kit.WebhookAsync(_kit.Transaction(session)));

        var booking = await _data.LoadAsync(id);
        Assert.Equal((BookingStatus.Confirmed, (DateTimeOffset?)null), (booking.Status, booking.ExpiresAt));
        await using var db = await _data.DbAsync();
        var invoice = await db.Invoices.SingleAsync(i => i.BookingId == id);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
        Assert.Equal(invoice.Id, (await _kit.PaymentAsync(session.Reference)).InvoiceId);
        Assert.True(await db.Notifications.AnyAsync(n => n.RelatedEntityId == id && n.TemplateKey == NotificationTemplateKeys.BookingConfirmed));
        Assert.False(await db.Notifications.AnyAsync(n => n.RelatedEntityId == id && n.TemplateKey == NotificationTemplateKeys.BookingPaidAwaitingConfirmation));
    }

    [Fact]
    public async Task Manual_confirmation_or_a_failed_confirm_rule_leaves_a_paid_request_waiting_for_staff()
    {
        await _kit.SettingsAsync(OnlinePaymentTiming.BeforeConfirmation);
        var (_, userId) = await _kit.RenterAsync();
        var manual = await _kit.RequestAsync(userId);
        Assert.Equal(WebhookOutcome.Accepted, await _kit.WebhookAsync(_kit.Transaction(await _kit.StartAsync(userId, manual))));

        // AutoOnPayment, but the renter has no license data and the driver service is off (with it on, the booking would
        // get a driver and pass, D26): paid Pending too, for staff to decide (D50).
        await _kit.SettingsAsync(OnlinePaymentTiming.BeforeConfirmation, mode: ConfirmationMode.AutoOnPayment);
        await _data.UpdateSettingsAsync(s => s.DriverEnabled = false);
        int blocked;
        try
        {
            var (_, unlicensed) = await _kit.RenterAsync(licensed: false);
            blocked = await _kit.RequestAsync(unlicensed);
            Assert.Equal(WebhookOutcome.Accepted, await _kit.WebhookAsync(_kit.Transaction(await _kit.StartAsync(unlicensed, blocked))));
        }
        finally
        {
            await _data.UpdateSettingsAsync(s => s.DriverEnabled = true);
        }

        await using var db = await _data.DbAsync();
        foreach (var id in new[] { manual, blocked })
        {
            var booking = await _data.LoadAsync(id);
            Assert.Equal((BookingStatus.Pending, (DateTimeOffset?)null), (booking.Status, booking.ExpiresAt));
            Assert.Equal(1140m, (await _kit.MoneyAsync(id)).NetPaid);
            Assert.True(await db.Notifications.AnyAsync(n => n.RelatedEntityId == id && n.TemplateKey == NotificationTemplateKeys.BookingPaidAwaitingConfirmation));
        }
    }

    [Fact]
    public async Task Unknown_transactions_references_and_unfinished_payments_are_ignored()
    {
        await _kit.SettingsAsync(OnlinePaymentTiming.AfterConfirmation);
        Assert.Equal(WebhookOutcome.Ignored, await _kit.WebhookAsync("tx_unknown"));

        var stranger = new PaymentSessionRequestDto(Guid.NewGuid(), 10m, PaymentCurrency.Code, _core.Time.GetUtcNow().AddMinutes(5), "X", "my/bookings");
        Assert.Equal(WebhookOutcome.Ignored, await _kit.WebhookAsync(_kit.Transaction(stranger)));

        var (customerId, userId) = await _kit.RenterAsync();
        var id = await _kit.ConfirmedAsync(customerId);
        var session = await _kit.StartAsync(userId, id);
        Assert.Equal(WebhookOutcome.Ignored, await _kit.WebhookAsync(_kit.Transaction(session, GatewayTransactionStatus.Pending)));
        Assert.Equal(PaymentStatus.Pending, (await _kit.PaymentAsync(session.Reference)).Status);
    }
}
