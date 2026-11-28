using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Reports;

/// <summary>Fixed dashboard thresholds (not client settings).</summary>
public static class DashboardRules
{
    /// <summary>An unpaid Pending request waiting longer than this is flagged (D31, D44); a paid one is highlighted (D50).</summary>
    public const int OldPendingHours = 24;

    /// <summary>An overdue rental puts the car's next booking at risk when that pickup minus the turnaround is within this many hours.</summary>
    public const int AtRiskHours = 24;
}

/// <summary>
/// The staff dashboard (Instructions §5): what each role sees is decided here, not in the screen.
/// Admin sees everything; Operations everything but money; Accountant money and online payments to refund;
/// Reception today's pickups and returns, fleet status, overdue rentals and Pending requests. Read only.
/// </summary>
public class DashboardService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public DashboardService(IDbContextFactory<AppDbContext> contextFactory, ICurrentUser currentUser, IClock clock)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<DashboardDto>> GetAsync()
    {
        var admin = _currentUser.IsInRole(AppRoles.Admin);
        var operations = _currentUser.IsInRole(AppRoles.Operations);
        var accountant = _currentUser.IsInRole(AppRoles.Accountant);
        var reception = _currentUser.IsInRole(AppRoles.Reception);
        if (!admin && !operations && !accountant && !reception)
        {
            return Result<DashboardDto>.Failure(CommonErrors.Forbidden);
        }

        var showsOperations = admin || operations || reception;
        var showsMoney = admin || accountant;
        var showsNeedsRefund = admin || operations || accountant;
        var showsMaintenance = admin || operations;

        await using var db = await _contextFactory.CreateDbContextAsync();
        var now = _clock.UtcNow;
        var today = _clock.Today;
        var settings = await db.RentalSettings.AsNoTracking().SingleAsync();

        IReadOnlyList<PendingRequestDto>? paidPending = null;
        IReadOnlyList<PendingRequestDto>? oldPending = null;
        if (showsOperations)
        {
            (paidPending, oldPending) = await PendingRequestsAsync(db, settings, now);
        }

        return new DashboardDto
        {
            Today = today,
            ShowsOperations = showsOperations,
            ShowsMoney = showsMoney,
            PickupsToday = showsOperations ? await PickupsTodayAsync(db, today, now) : null,
            ReturnsToday = showsOperations ? await ReturnsTodayAsync(db, today) : null,
            Fleet = showsOperations ? await FleetAsync(db) : null,
            Overdue = showsOperations ? await OverdueAsync(db, settings.TurnaroundMinutes, now) : null,
            PaidPending = paidPending,
            OldPending = oldPending,
            NeedsRefund = showsNeedsRefund ? await NeedsRefundAsync(db) : null,
            MaintenanceOverlaps = showsMaintenance ? await MaintenanceOverlapsAsync(db, settings.TurnaroundMinutes, now) : null,
            FailedNotifications = admin ? await db.Notifications.CountAsync(n => n.Status == NotificationStatus.Failed) : null,
            Revenue = showsMoney ? await RevenueAsync(db, today) : null,
        };
    }

    /// <summary>A booking with what the dashboard rules need beside the shown fields; Paid is money paid toward it (D39).</summary>
    private sealed record BookingRow(DashboardBookingDto Booking, int CarId, int GraceMinutes, DateTimeOffset CreatedAt, decimal TotalAmount, decimal Paid);

    private static IQueryable<BookingRow> Rows(AppDbContext db, IQueryable<Booking> bookings) => bookings.Select(b => new BookingRow(
        new DashboardBookingDto(
            b.Id,
            b.Number,
            b.Status,
            b.Customer!.FullName,
            b.Customer.Phone,
            b.Car!.Make + " " + b.Car.Model + " " + b.Car.Year,
            b.Car.PlateNumber,
            b.PickupDate,
            b.ReturnDate),
        b.CarId,
        b.GraceMinutes,
        b.CreatedAt,
        b.TotalAmount,
        RevenueSeries.Collected(db).Where(p => p.BookingId == b.Id)
            .Sum(p => (decimal?)(p.Kind == PaymentKind.Refund ? -p.Amount : p.Amount)) ?? 0m));

    private async Task<IReadOnlyList<DashboardBookingDto>> PickupsTodayAsync(AppDbContext db, DateOnly today, DateTimeOffset now)
    {
        var (start, end) = _clock.GetUtcRange(today);
        var rows = await Rows(db, db.Bookings.AsNoTracking()
                .Where(b => b.Status == BookingStatus.Confirmed && (b.ExpiresAt == null || b.ExpiresAt > now)
                    && b.PickupDate >= start && b.PickupDate < end)
                .OrderBy(b => b.PickupDate).ThenBy(b => b.Id))
            .ToListAsync();
        return rows.Select(r => r.Booking).ToList();
    }

    private async Task<IReadOnlyList<DashboardBookingDto>> ReturnsTodayAsync(AppDbContext db, DateOnly today)
    {
        var (start, end) = _clock.GetUtcRange(today);
        var rows = await Rows(db, db.Bookings.AsNoTracking()
                .Where(b => b.Status == BookingStatus.PickedUp && b.ReturnDate >= start && b.ReturnDate < end)
                .OrderBy(b => b.ReturnDate).ThenBy(b => b.Id))
            .ToListAsync();
        return rows.Select(r => r.Booking).ToList();
    }

    private static async Task<IReadOnlyList<FleetStatusCountDto>> FleetAsync(AppDbContext db)
    {
        var counts = await db.Cars.AsNoTracking()
            .Where(c => c.IsActive)
            .GroupBy(c => c.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync();
        return Enum.GetValues<CarStatus>()
            .Select(s => new FleetStatusCountDto(s, counts.FirstOrDefault(c => c.Status == s)?.Count ?? 0))
            .ToList();
    }

    /// <summary>
    /// D25, D31: a PickedUp booking past its return plus the saved grace. The next held booking of the car
    /// starts after this rental's pickup; it is at risk when its pickup minus the turnaround comes within
    /// <see cref="DashboardRules.AtRiskHours"/>, because the overdue rental occupies the car until it is back.
    /// </summary>
    private static async Task<IReadOnlyList<OverdueRentalDto>> OverdueAsync(AppDbContext db, int turnaroundMinutes, DateTimeOffset now)
    {
        var overdue = (await Rows(db, db.Bookings.AsNoTracking()
                    .Where(b => b.Status == BookingStatus.PickedUp && b.ReturnDate < now))
                .ToListAsync())
            .Where(r => r.Booking.ReturnDate.AddMinutes(r.GraceMinutes) < now)
            .OrderBy(r => r.Booking.ReturnDate).ThenBy(r => r.Booking.Id)
            .ToList();
        if (overdue.Count == 0)
        {
            return [];
        }

        var carIds = overdue.Select(r => r.CarId).Distinct().ToList();
        var held = await Rows(db, db.Bookings.AsNoTracking()
                .Where(b => carIds.Contains(b.CarId)
                    && (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed)
                    && (b.ExpiresAt == null || b.ExpiresAt > now)))
            .ToListAsync();

        var riskLimit = now.AddHours(DashboardRules.AtRiskHours);
        return overdue.Select(o =>
            {
                var next = held
                    .Where(n => n.CarId == o.CarId && n.Booking.PickupDate > o.Booking.PickupDate)
                    .OrderBy(n => n.Booking.PickupDate).ThenBy(n => n.Booking.Id)
                    .FirstOrDefault()?.Booking;
                var atRisk = next is not null && next.PickupDate.AddMinutes(-turnaroundMinutes) < riskLimit;
                return new OverdueRentalDto(o.Booking, next, atRisk);
            })
            .ToList();
    }

    /// <summary>
    /// Pending requests with no payment awaited (no ExpiresAt; one with a running deadline expires on its own,
    /// D44). Paid (D50): what was paid toward the booking reaches the required payment (D23, D51); listed
    /// always, old ones highlighted. Unpaid: listed only once older than <see cref="DashboardRules.OldPendingHours"/>.
    /// </summary>
    private static async Task<(IReadOnlyList<PendingRequestDto> Paid, IReadOnlyList<PendingRequestDto> Old)> PendingRequestsAsync(
        AppDbContext db, RentalSettings settings, DateTimeOffset now)
    {
        var rows = await Rows(db, db.Bookings.AsNoTracking()
                .Where(b => b.Status == BookingStatus.Pending && b.ExpiresAt == null)
                .OrderBy(b => b.CreatedAt).ThenBy(b => b.Id))
            .ToListAsync();

        var oldBefore = now.AddHours(-DashboardRules.OldPendingHours);
        var paid = new List<PendingRequestDto>();
        var old = new List<PendingRequestDto>();
        foreach (var row in rows)
        {
            var request = new PendingRequestDto(row.Booking, row.CreatedAt, row.Paid, row.CreatedAt < oldBefore);
            if (row.Paid > 0m && row.Paid >= Invoicing.RequiredPayment(settings, row.TotalAmount))
            {
                paid.Add(request);
            }
            else if (request.IsOld)
            {
                old.Add(request);
            }
        }

        return (paid, old);
    }

    private static async Task<IReadOnlyList<NeedsRefundDto>> NeedsRefundAsync(AppDbContext db) =>
        await db.Payments.AsNoTracking()
            .Where(p => p.NeedsRefund && p.Status == PaymentStatus.Succeeded)
            .OrderBy(p => p.PaidAt).ThenBy(p => p.Id)
            .Select(p => new NeedsRefundDto(p.BookingId, p.Booking!.Number, p.Booking.Customer!.FullName, p.Amount, p.PaidAt))
            .ToListAsync();

    /// <summary>
    /// D31: held Pending/Confirmed bookings whose car has a maintenance record overlapping the rental with the
    /// turnaround (an open record blocks from its start). They leave the list once moved to another car (D43),
    /// cancelled or expired. One row per booking, with the first record that overlaps it.
    /// </summary>
    private static async Task<IReadOnlyList<MaintenanceOverlapDto>> MaintenanceOverlapsAsync(AppDbContext db, int turnaroundMinutes, DateTimeOffset now)
    {
        var overlaps = await (
                from b in db.Bookings.AsNoTracking()
                where (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed)
                    && (b.ExpiresAt == null || b.ExpiresAt > now)
                from m in db.MaintenanceRecords.AsNoTracking()
                where m.CarId == b.CarId
                    && m.StartDate < b.ReturnDate.AddMinutes(turnaroundMinutes)
                    && (m.EndDate == null || m.EndDate > b.PickupDate.AddMinutes(-turnaroundMinutes))
                select new { BookingId = b.Id, m.Type, m.StartDate, m.EndDate, RecordId = m.Id })
            .ToListAsync();
        if (overlaps.Count == 0)
        {
            return [];
        }

        var ids = overlaps.Select(o => o.BookingId).Distinct().ToList();
        var bookings = await Rows(db, db.Bookings.AsNoTracking().Where(b => ids.Contains(b.Id))).ToListAsync();

        return overlaps
            .GroupBy(o => o.BookingId)
            .Select(g => (Record: g.OrderBy(o => o.StartDate).ThenBy(o => o.RecordId).First(), Booking: bookings.Single(b => b.Booking.Id == g.Key).Booking))
            .OrderBy(x => x.Booking.PickupDate).ThenBy(x => x.Booking.Id)
            .Select(x => new MaintenanceOverlapDto(x.Booking, x.Record.Type, x.Record.StartDate, x.Record.EndDate))
            .ToList();
    }

    private async Task<RevenueSnapshotDto> RevenueAsync(AppDbContext db, DateOnly today)
    {
        var windowStart = today.AddDays(-29);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var days = await RevenueSeries.DailyAsync(db, _clock, monthStart < windowStart ? monthStart : windowStart, today);

        var month = days.Where(d => d.Day >= monthStart).ToList();
        return new RevenueSnapshotDto(
            days[^1],
            month.Sum(d => d.Invoiced),
            month.Sum(d => d.Collected),
            days.Where(d => d.Day >= windowStart).ToList());
    }
}
