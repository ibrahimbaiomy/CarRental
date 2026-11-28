using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Handovers;
using CarRental.Core.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CarRental.Core.Bookings;

/// <summary>
/// Scheduled reminders (D58, D51, Instructions §7), run by the background worker each cycle after expiry:
/// <list type="bullet">
/// <item>Payment deadline (renter): a Confirmed booking with a running deadline (D51), once half the window from
/// confirmation to the deadline has passed. One per deadline value: moving it later makes a new one due, sent at once
/// if its midpoint has passed. Only while the deadline is still ahead.</item>
/// <item>Return (renter): a PickedUp booking from 24 hours before its return until the return, skipped when the
/// pickup was recorded less than 12 hours before that moment (a short rental needs no "return tomorrow" mail).
/// One per return time: an extension makes a new one due.</item>
/// <item>Overdue (operations): a PickedUp booking whose return plus its saved GraceMinutes (D25) has passed;
/// once per return time, whenever the job sees it (the booking is still out).</item>
/// </list>
/// Each reminder is a <see cref="BookingReminder"/> row saved with its outbox row in one transaction; the unique
/// index makes it go out once. Bookings are read without tracking, so their version (D55) never changes.
/// </summary>
public class BookingReminderService
{
    public const int BatchSize = 50;

    /// <summary>The return reminder goes this long before the return.</summary>
    public static readonly TimeSpan ReturnReminderLead = TimeSpan.FromHours(24);

    /// <summary>No return reminder when the pickup was this close to the reminder moment.</summary>
    public static readonly TimeSpan ReturnReminderMinAfterPickup = TimeSpan.FromHours(12);

    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly BookingNotifications _notifications;
    private readonly IClock _clock;
    private readonly ILogger<BookingReminderService> _logger;

    public BookingReminderService(
        IDbContextFactory<AppDbContext> contextFactory,
        BookingNotifications notifications,
        IClock clock,
        ILogger<BookingReminderService> logger)
    {
        _contextFactory = contextFactory;
        _notifications = notifications;
        _clock = clock;
        _logger = logger;
    }

    /// <returns>Number of reminders sent.</returns>
    public async Task<int> SendDueAsync(CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var due = new List<(int BookingId, BookingReminderKind Kind, DateTimeOffset TargetAt)>();

        await using (var db = await _contextFactory.CreateDbContextAsync(cancellationToken))
        {
            due.AddRange(await PaymentDeadlinesDueAsync(db, now, cancellationToken));
            due.AddRange(await ReturnsDueAsync(db, now, cancellationToken));
            due.AddRange(await OverdueAsync(db, now, cancellationToken));
        }

        var sent = 0;
        foreach (var (bookingId, kind, targetAt) in due)
        {
            if (await SendAsync(bookingId, kind, targetAt, now, cancellationToken))
            {
                sent++;
            }
        }

        return sent;
    }

    private static async Task<IEnumerable<(int, BookingReminderKind, DateTimeOffset)>> PaymentDeadlinesDueAsync(
        AppDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var candidates = await db.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.Confirmed && b.ExpiresAt != null && b.ExpiresAt > now && b.ConfirmedAt != null
                && !db.BookingReminders.Any(r => r.BookingId == b.Id && r.Kind == BookingReminderKind.PaymentDeadline && r.TargetAt == b.ExpiresAt))
            .OrderBy(b => b.ExpiresAt)
            .Select(b => new { b.Id, ConfirmedAt = b.ConfirmedAt!.Value, ExpiresAt = b.ExpiresAt!.Value })
            .Take(BatchSize * 4)
            .ToListAsync(cancellationToken);

        // Midpoint of the window from confirmation to the (possibly moved) deadline.
        return candidates
            .Where(c => c.ConfirmedAt + ((c.ExpiresAt - c.ConfirmedAt) / 2) <= now)
            .Take(BatchSize)
            .Select(c => (c.Id, BookingReminderKind.PaymentDeadline, c.ExpiresAt));
    }

    private static async Task<IEnumerable<(int, BookingReminderKind, DateTimeOffset)>> ReturnsDueAsync(
        AppDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var horizon = now + ReturnReminderLead;
        var minGap = ReturnReminderLead + ReturnReminderMinAfterPickup;
        var rows = await db.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.PickedUp && b.ReturnDate > now && b.ReturnDate <= horizon
                && !db.BookingReminders.Any(r => r.BookingId == b.Id && r.Kind == BookingReminderKind.Return && r.TargetAt == b.ReturnDate))
            .OrderBy(b => b.ReturnDate)
            .Select(b => new
            {
                b.Id,
                b.ReturnDate,
                PickedUpAt = db.Handovers.Where(h => h.BookingId == b.Id && h.Type == HandoverType.Pickup)
                    .Select(h => (DateTimeOffset?)h.HandledAt).FirstOrDefault() ?? b.PickupDate,
            })
            .Take(BatchSize * 4)
            .ToListAsync(cancellationToken);

        return rows
            .Where(r => r.ReturnDate - r.PickedUpAt >= minGap)
            .Take(BatchSize)
            .Select(r => (r.Id, BookingReminderKind.Return, r.ReturnDate));
    }

    private static async Task<IEnumerable<(int, BookingReminderKind, DateTimeOffset)>> OverdueAsync(
        AppDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var rows = await db.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.PickedUp && b.ReturnDate < now
                && !db.BookingReminders.Any(r => r.BookingId == b.Id && r.Kind == BookingReminderKind.Overdue && r.TargetAt == b.ReturnDate))
            .OrderBy(b => b.ReturnDate)
            .Select(b => new { b.Id, b.ReturnDate, b.GraceMinutes })
            .Take(BatchSize * 4)
            .ToListAsync(cancellationToken);

        return rows
            .Where(r => r.ReturnDate.AddMinutes(r.GraceMinutes) < now)
            .Take(BatchSize)
            .Select(r => (r.Id, BookingReminderKind.Overdue, r.ReturnDate));
    }

    /// <summary>One reminder in its own context: the row and its email commit together, or not at all.</summary>
    private async Task<bool> SendAsync(int bookingId, BookingReminderKind kind, DateTimeOffset targetAt, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var booking = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == bookingId, cancellationToken);

        db.BookingReminders.Add(new BookingReminder { BookingId = bookingId, Kind = kind, TargetAt = targetAt, SentAt = now });
        switch (kind)
        {
            case BookingReminderKind.PaymentDeadline:
                await _notifications.ToRenterAsync(db, booking, NotificationTemplateKeys.BookingPaymentReminder);
                break;
            case BookingReminderKind.Return:
                await _notifications.ToRenterAsync(db, booking, NotificationTemplateKeys.BookingReturnReminder);
                break;
            default:
                await _notifications.ToOperationsAsync(db, booking, NotificationTemplateKeys.BookingOverdue);
                break;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (SqlErrors.IsUniqueViolation(ex))
        {
            _logger.LogInformation("Reminder {Kind} for booking {BookingId} was already sent", kind, bookingId);
            return false;
        }
    }
}
