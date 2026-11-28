using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Billing;

// D51 with cash/card payments: settings switched to payment after confirmation with a 24 h deadline for the
// class, restored at the end. Bookings are 1000 + 14 % tax = 1140. Tests run one at a time.
public class PaymentDeadlineTests : IClassFixture<BookingFixture>, IAsyncLifetime
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public PaymentDeadlineTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    public Task InitializeAsync() => _data.UpdateSettingsAsync(s =>
    {
        s.OnlinePaymentTiming = OnlinePaymentTiming.AfterConfirmation;
        s.ConfirmedPaymentDueHours = 24;
        s.OnlinePaymentAmount = OnlinePaymentAmount.Total;
        s.AdvancePercent = 0;
    });

    public Task DisposeAsync() => _data.UpdateSettingsAsync(s =>
    {
        s.OnlinePaymentTiming = OnlinePaymentTiming.None;
        s.OnlinePaymentAmount = OnlinePaymentAmount.Total;
        s.AdvancePercent = 0;
    });

    [Fact]
    public async Task The_full_payment_clears_the_deadline_and_a_partial_one_does_not()
    {
        var id = await ConfirmedAsync();
        Assert.NotNull((await _data.LoadAsync(id)).ExpiresAt);

        Assert.True((await Pay(id, 1000m)).IsSuccess);
        Assert.NotNull((await _data.LoadAsync(id)).ExpiresAt);
        Assert.True((await Pay(id, 140m)).IsSuccess);
        Assert.Null((await _data.LoadAsync(id)).ExpiresAt);
    }

    [Fact]
    public async Task With_the_advance_option_the_advance_percent_clears_the_deadline()
    {
        await _data.UpdateSettingsAsync(s => { s.OnlinePaymentAmount = OnlinePaymentAmount.Advance; s.AdvancePercent = 30; });
        try
        {
            var id = await ConfirmedAsync();
            Assert.True((await Pay(id, 341.99m)).IsSuccess);
            Assert.NotNull((await _data.LoadAsync(id)).ExpiresAt);
            Assert.True((await Pay(id, 0.01m)).IsSuccess); // 30 % of 1140 = 342
            Assert.Null((await _data.LoadAsync(id)).ExpiresAt);
        }
        finally
        {
            await _data.UpdateSettingsAsync(s => { s.OnlinePaymentAmount = OnlinePaymentAmount.Total; s.AdvancePercent = 0; });
        }
    }

    [Fact]
    public async Task Cash_paid_for_a_pending_booking_awaiting_payment_makes_it_a_paid_pending_booking()
    {
        await _data.SetOpsEmailsAsync("ops@test.local");
        var id = await _data.RawBookingAsync(await _data.CarAsync(), await _data.LicensedCustomerAsync(), Now.AddDays(3), Now.AddDays(4),
            BookingStatus.Pending, expiresAt: Now.AddMinutes(30), change: b => { b.Subtotal = 1000m; b.TaxAmount = 140m; b.TotalAmount = 1140m; });

        Assert.True((await Pay(id, 1140m)).IsSuccess);

        var booking = await _data.LoadAsync(id);
        Assert.Equal((BookingStatus.Pending, (DateTimeOffset?)null), (booking.Status, booking.ExpiresAt)); // waits for staff (D50)
        await using var db = await _data.DbAsync();
        Assert.True(await db.Notifications.AnyAsync(n => n.RelatedEntityType == nameof(Booking) && n.RelatedEntityId == id
            && n.TemplateKey == NotificationTemplateKeys.BookingPaidAwaitingConfirmation));
    }

    [Fact]
    public async Task No_payment_once_the_deadline_has_passed()
    {
        var id = await ConfirmedAsync();
        _core.Time.Advance(TimeSpan.FromHours(24));

        Assert.Equal(BookingErrors.DeadlinePassed, (await Pay(id, 1140m)).Errors.Single().Code);
    }

    [Fact]
    public async Task Staff_extend_the_deadline_within_the_rules_and_can_waive_it()
    {
        var id = await ConfirmedAsync(daysFromToday: 4);
        var booking = await _data.LoadAsync(id);
        var deadlineLocal = _data.Clock.ToLocal(booking.ExpiresAt!.Value).DateTime;
        var pickupLocal = _data.Clock.ToLocal(booking.PickupDate).DateTime;
        var later = RoundUp(deadlineLocal.AddHours(24));
        Assert.True((await Bookings().GetAsync(id)).Value.Actions.Deadline);

        _data.ActAsStaff(AppRoles.Accountant);
        Assert.Equal(CommonErrors.Forbidden, (await Extend(id, later)).Errors.Single().Code);
        _data.ActAsStaff();
        Assert.Equal(BookingErrors.InvalidTimeStep, (await Extend(id, later.AddMinutes(10))).Errors.Single().Code);
        Assert.Equal(BookingErrors.DeadlineNotLater, (await Extend(id, RoundUp(deadlineLocal.AddHours(-2)))).Errors.Single().Code);
        Assert.Equal(BookingErrors.DeadlineAfterPickup, (await Extend(id, pickupLocal.AddMinutes(30))).Errors.Single().Code);

        Assert.True((await Extend(id, later)).IsSuccess);
        Assert.Equal(_data.Utc(later), (await _data.LoadAsync(id)).ExpiresAt);

        Assert.True((await Bookings().WaivePaymentDeadlineAsync(id, await _data.VersionAsync(id))).IsSuccess);
        Assert.Null((await _data.LoadAsync(id)).ExpiresAt);
        Assert.False((await Bookings().GetAsync(id)).Value.Actions.Deadline);
        Assert.Equal(BookingErrors.NoDeadline, (await Bookings().WaivePaymentDeadlineAsync(id, await _data.VersionAsync(id))).Errors.Single().Code);
    }

    [Fact]
    public async Task A_deadline_that_passed_is_not_moved_and_a_stale_screen_changes_nothing()
    {
        var id = await ConfirmedAsync(daysFromToday: 4);
        var stale = await _data.VersionAsync(id);
        Assert.True((await Pay(id, 10m)).IsSuccess);
        Assert.Equal(CommonErrors.ConcurrencyConflict, (await Bookings().WaivePaymentDeadlineAsync(id, stale)).Errors.Single().Code);

        _core.Time.Advance(TimeSpan.FromHours(25));
        Assert.Equal(BookingErrors.DeadlinePassed, (await Bookings().WaivePaymentDeadlineAsync(id, await _data.VersionAsync(id))).Errors.Single().Code);
        Assert.False((await Bookings().GetAsync(id)).Value.Actions.Deadline);
    }

    // ---------- helpers ----------

    private BookingService Bookings() => _data.Bookings();

    private BillingService Billing() => _core.CreateScope().ServiceProvider.GetRequiredService<BillingService>();

    private static DateTime RoundUp(DateTime local)
    {
        var minutes = (int)Math.Ceiling(local.TimeOfDay.TotalMinutes / 30) * 30;
        return local.Date.AddMinutes(minutes);
    }

    private async Task<int> ConfirmedAsync(int daysFromToday = 3)
    {
        var result = await Bookings().CreateAsync(new BookingRequestDto
        {
            CarId = await _data.CarAsync(1000m),
            CustomerId = await _data.LicensedCustomerAsync(),
            PickupLocal = _data.LocalAt(daysFromToday, 10),
            ReturnLocal = _data.LocalAt(daysFromToday + 1, 10),
            ConfirmNow = true,
        });
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(e => e.Code)));
        return result.Value.Id;
    }

    private async Task<Result> Pay(int id, decimal amount) =>
        await Billing().RecordPaymentAsync(id, new PaymentRecordDto { Amount = amount }, await _data.VersionAsync(id));

    private async Task<Result> Extend(int id, DateTime local) =>
        await Bookings().ExtendPaymentDeadlineAsync(id, local, await _data.VersionAsync(id));
}
