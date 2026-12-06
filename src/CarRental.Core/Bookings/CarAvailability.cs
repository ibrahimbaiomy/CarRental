using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Maintenance;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Bookings;

/// <summary>
/// Overlap protection (D31). Every create, extend, reassign and confirm runs inside a transaction that
/// first locks the car row with <see cref="LockCarAsync"/>, then checks <see cref="HasConflictAsync"/>, then
/// saves. Saving a maintenance record takes the same lock. This is the only code that issues locking SQL
/// (Instructions §9).
/// </summary>
internal static class CarAvailability
{
    /// <summary>End used for an open maintenance record (no end date): later than any booking.</summary>
    internal static readonly DateTimeOffset OpenEnd = new(9000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Locks the car row until the transaction ends, so a second booking for the same car waits here and
    /// then sees the first one. SQL Server specific (D7): UPDLOCK, ROWLOCK. Must run inside a transaction.
    /// Works with READ_COMMITTED_SNAPSHOT too: the overlap query runs after the lock is granted, so its
    /// statement snapshot already includes the other transaction's committed booking.
    /// </summary>
    public static async Task<Car?> LockCarAsync(AppDbContext db, int carId, CancellationToken cancellationToken = default)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The car lock must be taken inside a transaction (D31).");
        }

        return await db.Cars
            .FromSqlInterpolated($"SELECT * FROM [Cars] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {carId}")
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Bookings that hold a car (D31, D44, D51): Pending and Confirmed until their <c>ExpiresAt</c> passes
    /// (no deadline = no expiry), and PickedUp always.
    /// </summary>
    public static IQueryable<Booking> Holding(AppDbContext db, DateTimeOffset now) =>
        db.Bookings.Where(b =>
            b.Status == BookingStatus.PickedUp
            || ((b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed)
                && (b.ExpiresAt == null || b.ExpiresAt > now)));

    /// <summary>
    /// True when another holding booking or a maintenance record overlaps [start, end] including the
    /// turnaround buffer (D41): conflict when NewStart &lt; ExistingEnd + T and NewEnd + T &gt; ExistingStart.
    /// A PickedUp booking past its return date holds the car until now (effective end = later of ReturnDate
    /// and now); an open maintenance record (no end date) holds it from its start until it is closed.
    /// </summary>
    public static async Task<bool> HasConflictAsync(
        AppDbContext db,
        int carId,
        DateTimeOffset start,
        DateTimeOffset end,
        int turnaroundMinutes,
        DateTimeOffset now,
        int excludeBookingId = 0,
        CancellationToken cancellationToken = default)
    {
        return await Conflicting(db, start, end, turnaroundMinutes, now, excludeBookingId).AnyAsync(b => b.CarId == carId, cancellationToken)
            || await MaintenanceConflicting(db, start, end, turnaroundMinutes).AnyAsync(m => m.CarId == carId, cancellationToken);
    }

    /// <summary>
    /// The cars of <paramref name="cars"/> with no holding booking and no maintenance record overlapping
    /// [start, end] with the turnaround (the condition of <see cref="HasConflictAsync"/>). Used without a
    /// lock only to list free cars for display; the decision is always taken again under the lock.
    /// </summary>
    public static IQueryable<Car> WhereFree(
        this IQueryable<Car> cars,
        AppDbContext db,
        DateTimeOffset start,
        DateTimeOffset end,
        int turnaroundMinutes,
        DateTimeOffset now,
        int excludeBookingId = 0)
    {
        var bookings = Conflicting(db, start, end, turnaroundMinutes, now, excludeBookingId);
        var maintenance = MaintenanceConflicting(db, start, end, turnaroundMinutes);
        return cars.Where(c => !bookings.Any(b => b.CarId == c.Id) && !maintenance.Any(m => m.CarId == c.Id));
    }

    /// <summary>
    /// Holding bookings of any car that overlap [start, end] with the turnaround (the booking part of
    /// <see cref="HasConflictAsync"/>).
    /// </summary>
    public static IQueryable<Booking> Conflicting(
        AppDbContext db,
        DateTimeOffset start,
        DateTimeOffset end,
        int turnaroundMinutes,
        DateTimeOffset now,
        int excludeBookingId = 0)
    {
        var startMinusTurnaround = start.AddMinutes(-turnaroundMinutes);
        var endPlusTurnaround = end.AddMinutes(turnaroundMinutes);

        return Holding(db, now).Where(
            b => b.Id != excludeBookingId
                && b.PickupDate < endPlusTurnaround
                && (b.Status == BookingStatus.PickedUp && b.ReturnDate < now ? now : b.ReturnDate) > startMinusTurnaround);
    }

    /// <summary>
    /// Maintenance records of any car that overlap [start, end] with the turnaround (D41), same condition
    /// as bookings (the maintenance part of <see cref="HasConflictAsync"/>); an open record blocks
    /// everything after its start.
    /// </summary>
    public static IQueryable<MaintenanceRecord> MaintenanceConflicting(
        AppDbContext db,
        DateTimeOffset start,
        DateTimeOffset end,
        int turnaroundMinutes,
        int excludeMaintenanceId = 0)
    {
        var startMinusTurnaround = start.AddMinutes(-turnaroundMinutes);
        var endPlusTurnaround = end.AddMinutes(turnaroundMinutes);

        return db.MaintenanceRecords.Where(
            m => m.Id != excludeMaintenanceId
                && m.StartDate < endPlusTurnaround
                && (m.EndDate == null || m.EndDate > startMinusTurnaround));
    }

    /// <summary>
    /// When the car is taken between now and <paramref name="until"/>, for display to the renter (D31):
    /// each holding booking and maintenance record widened by the turnaround on both sides (D41), so a new
    /// booking may end at a period's start or begin at its end; an open maintenance record runs to
    /// <paramref name="until"/>. Overlapping periods are merged and starts before now (or before <paramref name="from"/>,
    /// when later) are clipped to it. <paramref name="excludeBookingId"/> leaves one booking out (for its own extension).
    /// Times are UTC, ordered. A hint only; the decision is taken under the lock.
    /// </summary>
    public static async Task<IReadOnlyList<(DateTimeOffset From, DateTimeOffset To)>> BusyPeriodsAsync(
        AppDbContext db,
        int carId,
        DateTimeOffset now,
        DateTimeOffset until,
        int turnaroundMinutes,
        DateTimeOffset? from = null,
        int excludeBookingId = 0)
    {
        var start = from is DateTimeOffset f && f > now ? f : now;
        var bookings = await Conflicting(db, start, until, turnaroundMinutes, now, excludeBookingId)
            .Where(b => b.CarId == carId)
            .Select(b => new
            {
                Start = b.PickupDate,
                End = b.Status == BookingStatus.PickedUp && b.ReturnDate < now ? now : b.ReturnDate,
            })
            .ToListAsync();
        var maintenance = await MaintenanceConflicting(db, start, until, turnaroundMinutes)
            .Where(m => m.CarId == carId)
            .Select(m => new { Start = m.StartDate, m.EndDate })
            .ToListAsync();

        var rows = bookings
            .Select(b => (From: b.Start.AddMinutes(-turnaroundMinutes), To: b.End.AddMinutes(turnaroundMinutes)))
            .Concat(maintenance.Select(m => (
                From: m.Start.AddMinutes(-turnaroundMinutes),
                To: m.EndDate is DateTimeOffset end ? end.AddMinutes(turnaroundMinutes) : until)))
            .OrderBy(r => r.From);

        var periods = new List<(DateTimeOffset From, DateTimeOffset To)>();
        foreach (var (rowFrom, to) in rows)
        {
            var periodFrom = rowFrom < start ? start : rowFrom;
            if (periods.Count > 0 && periodFrom <= periods[^1].To)
            {
                if (to > periods[^1].To)
                {
                    periods[^1] = (periods[^1].From, to);
                }

                continue;
            }

            periods.Add((periodFrom, to));
        }

        return periods;
    }

    /// <summary>A car can be booked only when active and not out of service (D31, D32).</summary>
    public static bool IsBookable(Car car) => car.IsActive && car.Status != CarStatus.OutOfService;
}
