using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Fleet;

/// <summary>
/// Keeps the display field <see cref="Car.Status"/> in line with bookings and maintenance (D32). It is
/// never the source of truth for availability. Order: OutOfService (set by staff, never overwritten
/// here), then Rented (a PickedUp booking), Maintenance (a record active now), Booked (a Confirmed booking
/// still holding the car whose pickup is today in company-local time or has passed without a pickup),
/// else Available. Services refresh the cars they changed after committing; the background worker
/// refreshes every car each cycle, because Booked and Maintenance also change with the time of day.
/// </summary>
public class CarStatusService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly IClock _clock;

    public CarStatusService(IDbContextFactory<AppDbContext> contextFactory, IClock clock)
    {
        _contextFactory = contextFactory;
        _clock = clock;
    }

    public static CarStatus Derive(bool rented, bool inMaintenance, bool booked) =>
        rented ? CarStatus.Rented
        : inMaintenance ? CarStatus.Maintenance
        : booked ? CarStatus.Booked
        : CarStatus.Available;

    /// <summary>Recalculates the given cars (no-op for an empty list).</summary>
    public Task<int> RefreshAsync(params int[] carIds) =>
        carIds.Length == 0 ? Task.FromResult(0) : RefreshCoreAsync(carIds, CancellationToken.None);

    /// <summary>Recalculates every car; returns how many changed.</summary>
    public Task<int> RefreshAllAsync(CancellationToken cancellationToken = default) => RefreshCoreAsync(null, cancellationToken);

    private async Task<int> RefreshCoreAsync(int[]? carIds, CancellationToken cancellationToken)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var now = _clock.UtcNow;
        var endOfToday = _clock.GetUtcRange(_clock.Today).EndUtc;

        var query = db.Cars.Where(c => c.Status != CarStatus.OutOfService);
        if (carIds is not null)
        {
            query = query.Where(c => carIds.Contains(c.Id));
        }

        var rows = await query
            .Select(c => new
            {
                Car = c,
                Rented = db.Bookings.Any(b => b.CarId == c.Id && b.Status == BookingStatus.PickedUp),
                InMaintenance = db.MaintenanceRecords.Any(m => m.CarId == c.Id && m.StartDate <= now && (m.EndDate == null || m.EndDate > now)),
                Booked = db.Bookings.Any(b => b.CarId == c.Id && b.Status == BookingStatus.Confirmed && b.PickupDate < endOfToday
                    && (b.ExpiresAt == null || b.ExpiresAt > now)),
            })
            .ToListAsync(cancellationToken);

        var changed = 0;
        foreach (var row in rows)
        {
            // Only a real change is written: an unchanged car keeps its RowVersion, so an open car editor is
            // not disturbed by the worker cycle.
            var status = Derive(row.Rented, row.InMaintenance, row.Booked);
            if (row.Car.Status != status)
            {
                row.Car.Status = status;
                changed++;
            }
        }

        if (changed == 0)
        {
            return 0;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A staff edit (for example OutOfService) won the race; the next refresh reads it again.
            return 0;
        }

        return changed;
    }
}
