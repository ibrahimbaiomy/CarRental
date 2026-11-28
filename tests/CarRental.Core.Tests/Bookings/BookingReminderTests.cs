using CarRental.Core.Bookings;
using CarRental.Core.Handovers;
using CarRental.Core.Notifications;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Bookings;

// Scheduled reminders (D58, D51): payment deadline at half the window, return 24 h before, overdue after the
// saved grace. One database and one fake clock (only moves forward); tests run one at a time.
public class BookingReminderTests : IClassFixture<BookingFixture>, IAsyncLifetime
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public BookingReminderTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    public Task InitializeAsync() => _data.SetOpsEmailsAsync("ops@test.local");

    public Task DisposeAsync() => _data.SetOpsEmailsAsync(null);

    [Fact]
    public async Task Payment_reminder_goes_once_at_half_the_window_and_again_for_a_moved_deadline()
    {
        // Confirmed now with a 24 h deadline: reminder due at +12 h.
        var id = await ConfirmedWithDeadlineAsync(Now, Now.AddHours(24));
        var version = (await _data.LoadAsync(id)).RowVersion;

        _core.Time.Advance(TimeSpan.FromHours(11.9));
        await SendAsync();
        Assert.Equal(0, await RemindersAsync(id, NotificationTemplateKeys.BookingPaymentReminder));

        _core.Time.Advance(TimeSpan.FromHours(0.2));
        await SendAsync();
        await SendAsync();
        Assert.Equal(1, await RemindersAsync(id, NotificationTemplateKeys.BookingPaymentReminder));
        Assert.Equal(version, (await _data.LoadAsync(id)).RowVersion); // the job never touches the booking (D55)

        // Staff move the deadline 4 h later (D51): a new reminder is due at the new midpoint (+14 h).
        await ChangeAsync(id, b => b.ExpiresAt = b.ExpiresAt!.Value.AddHours(4));
        await SendAsync();
        Assert.Equal(1, await RemindersAsync(id, NotificationTemplateKeys.BookingPaymentReminder));
        _core.Time.Advance(TimeSpan.FromHours(2));
        await SendAsync();
        Assert.Equal(2, await RemindersAsync(id, NotificationTemplateKeys.BookingPaymentReminder));

        // Two hours on (+16 h), moved again by 1 h: its midpoint (+14.5 h) has passed, so it is sent at once.
        _core.Time.Advance(TimeSpan.FromHours(2));
        await ChangeAsync(id, b => b.ExpiresAt = b.ExpiresAt!.Value.AddHours(1));
        await SendAsync();
        Assert.Equal(3, await RemindersAsync(id, NotificationTemplateKeys.BookingPaymentReminder));
        var body = await LastBodyAsync(id, NotificationTemplateKeys.BookingPaymentReminder);
        Assert.Contains(_data.Clock.ToLocal((await _data.LoadAsync(id)).ExpiresAt!.Value).ToString("HH:mm"), body); // {{Deadline}}
    }

    [Fact]
    public async Task No_payment_reminder_for_a_pending_request_a_passed_deadline_or_a_paid_booking()
    {
        var customer = await RenterCustomerAsync();
        var pending = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddDays(3), Now.AddDays(4),
            BookingStatus.Pending, expiresAt: Now.AddMinutes(30), change: b => b.ConfirmedAt = null);
        var lapsed = await ConfirmedWithDeadlineAsync(Now.AddHours(-30), Now.AddMinutes(-1));
        var paid = await ConfirmedWithDeadlineAsync(Now.AddHours(-20), null);

        _core.Time.Advance(TimeSpan.FromMinutes(20));
        await SendAsync();

        Assert.Equal(0, await RemindersAsync(pending, NotificationTemplateKeys.BookingPaymentReminder));
        Assert.Equal(0, await RemindersAsync(lapsed, NotificationTemplateKeys.BookingPaymentReminder));
        Assert.Equal(0, await RemindersAsync(paid, NotificationTemplateKeys.BookingPaymentReminder));
    }

    [Fact]
    public async Task Return_reminder_goes_24_hours_before_the_return_and_again_after_an_extension()
    {
        var id = await PickedUpAsync(pickedUpAt: Now, ret: Now.AddDays(3));

        _core.Time.Advance(TimeSpan.FromDays(2) - TimeSpan.FromMinutes(1));
        await SendAsync();
        Assert.Equal(0, await RemindersAsync(id, NotificationTemplateKeys.BookingReturnReminder));

        _core.Time.Advance(TimeSpan.FromMinutes(2));
        await SendAsync();
        await SendAsync();
        Assert.Equal(1, await RemindersAsync(id, NotificationTemplateKeys.BookingReturnReminder));

        // Extended by two days (D28): a new reminder becomes due for the new return.
        await ChangeAsync(id, b => b.ReturnDate = b.ReturnDate.AddDays(2));
        await SendAsync();
        Assert.Equal(1, await RemindersAsync(id, NotificationTemplateKeys.BookingReturnReminder));
        _core.Time.Advance(TimeSpan.FromDays(2));
        await SendAsync();
        Assert.Equal(2, await RemindersAsync(id, NotificationTemplateKeys.BookingReturnReminder));
    }

    [Fact]
    public async Task A_short_rental_gets_no_return_reminder()
    {
        // Picked up 30 h before the return: the reminder moment is only 6 h after the pickup.
        var id = await PickedUpAsync(pickedUpAt: Now, ret: Now.AddHours(30));

        _core.Time.Advance(TimeSpan.FromHours(10));
        await SendAsync();

        Assert.Equal(0, await RemindersAsync(id, NotificationTemplateKeys.BookingReturnReminder));
    }

    [Fact]
    public async Task Overdue_alert_goes_to_operations_once_after_the_saved_grace_and_again_after_an_extension()
    {
        var id = await PickedUpAsync(pickedUpAt: Now.AddDays(-3), ret: Now.AddHours(1), graceMinutes: 30);

        _core.Time.Advance(TimeSpan.FromMinutes(89));
        await SendAsync();
        Assert.Equal(0, await RemindersAsync(id, NotificationTemplateKeys.BookingOverdue));

        _core.Time.Advance(TimeSpan.FromMinutes(2));
        await SendAsync();
        await SendAsync();
        Assert.Equal(1, await RemindersAsync(id, NotificationTemplateKeys.BookingOverdue));
        await using (var db = await _data.DbAsync())
        {
            var overdue = await db.Notifications.SingleAsync(n => n.RelatedEntityId == id && n.TemplateKey == NotificationTemplateKeys.BookingOverdue);
            Assert.Equal("ops@test.local", overdue.Recipient);
            Assert.Contains($"href=\"{TestAccountLinkBuilder.BaseUrl}admin/bookings\"", overdue.Body);
        }

        // Still out days later: no repeat. Extended, then overdue again: one more.
        _core.Time.Advance(TimeSpan.FromDays(1));
        await SendAsync();
        Assert.Equal(1, await RemindersAsync(id, NotificationTemplateKeys.BookingOverdue));
        await ChangeAsync(id, b => b.ReturnDate = Now.AddHours(2));
        _core.Time.Advance(TimeSpan.FromHours(3));
        await SendAsync();
        Assert.Equal(2, await RemindersAsync(id, NotificationTemplateKeys.BookingOverdue));

        // Returned: nothing more.
        await ChangeAsync(id, b => b.Status = BookingStatus.Completed);
        await ChangeAsync(id, b => b.ReturnDate = Now.AddHours(-5));
        await SendAsync();
        Assert.Equal(2, await RemindersAsync(id, NotificationTemplateKeys.BookingOverdue));
    }

    [Fact]
    public async Task Parallel_runs_send_each_reminder_once()
    {
        var id = await PickedUpAsync(pickedUpAt: Now.AddDays(-2), ret: Now.AddMinutes(-90), graceMinutes: 0);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(SendAsync)));

        Assert.Equal(1, await RemindersAsync(id, NotificationTemplateKeys.BookingOverdue));
        await using var db = await _data.DbAsync();
        Assert.Equal(1, await db.BookingReminders.CountAsync(r => r.BookingId == id && r.Kind == BookingReminderKind.Overdue));
    }

    [Fact]
    public async Task Return_reminder_is_24_real_hours_before_the_return_on_both_DST_nights()
    {
        // The next two offset changes of the company zone (Africa/Cairo): spring forward, then fall back, or the reverse.
        foreach (var change in NextOffsetChanges(2))
        {
            // Return 10 h after the change: the reminder moment (24 real hours earlier) lies before it.
            var ret = change.AddHours(10);
            if (Now < ret.AddDays(-4))
            {
                _core.Time.Advance(ret.AddDays(-4) - Now);
            }

            var id = await PickedUpAsync(pickedUpAt: Now, ret: ret);
            _core.Time.Advance(ret.AddHours(-24) - Now - TimeSpan.FromMinutes(1));
            await SendAsync();
            Assert.Equal(0, await RemindersAsync(id, NotificationTemplateKeys.BookingReturnReminder));

            _core.Time.Advance(TimeSpan.FromMinutes(1));
            await SendAsync();
            Assert.Equal(1, await RemindersAsync(id, NotificationTemplateKeys.BookingReturnReminder));
            // The night lies in between: 24 real hours are 23 or 25 wall-clock hours here.
            Assert.NotEqual(_data.Clock.ToLocal(ret).Offset, _data.Clock.ToLocal(Now).Offset);
            Assert.NotEqual(TimeSpan.FromHours(24), _data.Clock.ToLocal(ret).DateTime - _data.Clock.ToLocal(Now).DateTime);
        }
    }

    private IEnumerable<DateTimeOffset> NextOffsetChanges(int count)
    {
        var found = new List<DateTimeOffset>();
        var t = Now;
        var offset = _data.Clock.ToLocal(t).Offset;
        for (var i = 0; i < 24 * 800 && found.Count < count; i++)
        {
            t = t.AddHours(1);
            var next = _data.Clock.ToLocal(t).Offset;
            if (next != offset)
            {
                found.Add(t);
                offset = next;
            }
        }

        Assert.Equal(count, found.Count); // the company zone must have DST for this test
        return found;
    }

    private async Task<int> RenterCustomerAsync() => await _data.LicensedCustomerAsync($"rem.{Guid.NewGuid():N}@test.local");

    private async Task<int> ConfirmedWithDeadlineAsync(DateTimeOffset confirmedAt, DateTimeOffset? deadline) =>
        await _data.RawBookingAsync(await _data.CarAsync(), await RenterCustomerAsync(), Now.AddDays(5), Now.AddDays(6),
            BookingStatus.Confirmed, expiresAt: deadline, change: b => b.ConfirmedAt = confirmedAt);

    private async Task<int> PickedUpAsync(DateTimeOffset pickedUpAt, DateTimeOffset ret, int? graceMinutes = null)
    {
        var id = await _data.RawBookingAsync(await _data.CarAsync(), await RenterCustomerAsync(), pickedUpAt, ret, BookingStatus.PickedUp,
            change: b =>
            {
                b.ConfirmedAt = pickedUpAt.AddDays(-1);
                if (graceMinutes is int grace)
                {
                    b.GraceMinutes = grace;
                }
            });

        await using var db = await _data.DbAsync();
        db.Handovers.Add(new Handover { BookingId = id, Type = HandoverType.Pickup, Odometer = 10, FuelLevel = FuelLevel.Full, HandledAt = pickedUpAt });
        await db.SaveChangesAsync();
        return id;
    }

    private async Task ChangeAsync(int id, Action<Booking> change)
    {
        await using var db = await _data.DbAsync();
        change(await db.Bookings.SingleAsync(b => b.Id == id));
        await db.SaveChangesAsync();
    }

    private async Task SendAsync()
    {
        await using var scope = _core.CreateScope();
        await scope.ServiceProvider.GetRequiredService<BookingReminderService>().SendDueAsync();
    }

    private async Task<int> RemindersAsync(int bookingId, string templateKey)
    {
        await using var db = await _data.DbAsync();
        return await db.Notifications.CountAsync(n => n.RelatedEntityId == bookingId && n.TemplateKey == templateKey);
    }

    private async Task<string> LastBodyAsync(int bookingId, string templateKey)
    {
        await using var db = await _data.DbAsync();
        return await db.Notifications.Where(n => n.RelatedEntityId == bookingId && n.TemplateKey == templateKey)
            .OrderByDescending(n => n.Id).Select(n => n.Body).FirstAsync();
    }
}
