using CarRental.Core.Data;
using CarRental.Core.Fleet;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Bookings;

/// <summary>
/// Overlap protection (D31). Every create, extend, reassign and confirm runs inside a transaction that
/// first locks the car row with <see cref="LockCarAsync"/>, then checks <see cref="HasConflictAsync"/>, then
/// saves. This is the only code that issues locking SQL (Instructions §9).
/// </summary>
internal static class CarAvailability
{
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
    /// True when another holding booking overlaps [start, end] including the turnaround buffer (D41):
    /// conflict when NewStart &lt; ExistingEnd + T and NewEnd + T &gt; ExistingStart. A PickedUp booking past
    /// its return date holds the car until now (effective end = later of ReturnDate and now).
    /// Maintenance records join this check in Session 5.
    /// </summary>
    public static Task<bool> HasConflictAsync(
        AppDbContext db,
        int carId,
        DateTimeOffset start,
        DateTimeOffset end,
        int turnaroundMinutes,
        DateTimeOffset now,
        int excludeBookingId = 0,
        CancellationToken cancellationToken = default)
    {
        return Conflicting(db, start, end, turnaroundMinutes, now, excludeBookingId).AnyAsync(b => b.CarId == carId, cancellationToken);
    }

    /// <summary>
    /// Holding bookings of any car that overlap [start, end] with the turnaround (the condition of
    /// <see cref="HasConflictAsync"/>). Used without a lock only to list free cars for display; the
    /// decision is always taken again under the lock.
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

    /// <summary>A car can be booked only when active and not out of service (D31, D32).</summary>
    public static bool IsBookable(Car car) => car.IsActive && car.Status != CarStatus.OutOfService;
}
