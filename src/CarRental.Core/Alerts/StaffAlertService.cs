using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Alerts;

/// <summary>Error codes of the alerts (localized as <c>Error.{Code}</c>).</summary>
public static class StaffAlertErrors
{
    /// <summary>The booking, incident or maintenance record was deleted after the alert.</summary>
    public const string TargetGone = "Alerts.TargetGone";
}

/// <summary>
/// The signed-in staff user's alerts (D72): count, latest, paged list, open (marks read and returns the target) and
/// mark all as read. Every query filters by the current user inside the service; soft-deleted alerts never show.
/// The worker soft-deletes alerts older than <see cref="RetentionDays"/>.
/// </summary>
public class StaffAlertService
{
    public const int RetentionDays = 90;

    private const int CleanupBatch = 1000;

    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly IStaffAlertPublisher _publisher;

    public StaffAlertService(IDbContextFactory<AppDbContext> contextFactory, ICurrentUser currentUser, IClock clock, IStaffAlertPublisher publisher)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _clock = clock;
        _publisher = publisher;
    }

    /// <summary>The current user's id when they are staff; alerts are for staff only.</summary>
    private int? StaffUserId =>
        _currentUser.UserId is int id && AppRoles.Staff.Any(_currentUser.IsInRole) ? id : null;

    public async Task<int> UnreadCountAsync()
    {
        if (StaffUserId is not int userId)
        {
            return 0;
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        return await db.StaffAlerts.CountAsync(a => a.UserId == userId && a.ReadAt == null);
    }

    /// <summary>The newest alerts, read or not, for the bell.</summary>
    public async Task<IReadOnlyList<StaffAlertDto>> LatestAsync(int take = 10)
    {
        if (StaffUserId is not int userId)
        {
            return [];
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        return await Project(db.StaffAlerts.AsNoTracking()
                .Where(a => a.UserId == userId)
                .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
                .Take(Math.Clamp(take, 1, 50)))
            .ToListAsync();
    }

    /// <summary>The given alerts when they are the current user's (others are left out): a live push names them by id.</summary>
    public async Task<IReadOnlyList<StaffAlertDto>> ByIdsAsync(IReadOnlyCollection<long> ids)
    {
        if (StaffUserId is not int userId || ids.Count == 0)
        {
            return [];
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        return await Project(db.StaffAlerts.AsNoTracking()
                .Where(a => a.UserId == userId && ids.Contains(a.Id))
                .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id))
            .ToListAsync();
    }

    public async Task<Result<PagedResult<StaffAlertDto>>> ListAsync(StaffAlertFilterDto filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (StaffUserId is not int userId)
        {
            return Result<PagedResult<StaffAlertDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var query = db.StaffAlerts.AsNoTracking().Where(a => a.UserId == userId);
        if (filter.UnreadOnly)
        {
            query = query.Where(a => a.ReadAt == null);
        }

        return await ListSort.PageAsync(query, filter.Page, a => new StaffAlertDto(
            a.Id, a.Kind, a.Number, a.CustomerName, a.CarLabel, a.Plate, a.Amount, a.Count, a.CreatedAt, a.ReadAt != null));
    }

    /// <summary>Newest first (D69); the list has no other order.</summary>
    public static SortMap<StaffAlert> ListSort { get; } =
        new SortMap<StaffAlert>(q => q.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id), q => q.ThenByDescending(a => a.Id));

    /// <summary>
    /// Marks the alert read and returns what it opens. Another user's alert is "not found"; a target deleted since
    /// the alert is <see cref="StaffAlertErrors.TargetGone"/> (the alert is still marked read). The target's own
    /// service checks the roles again when it opens.
    /// </summary>
    public async Task<Result<StaffAlertTargetDto>> OpenAsync(long alertId)
    {
        if (StaffUserId is not int userId)
        {
            return Result<StaffAlertTargetDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var alert = await db.StaffAlerts.SingleOrDefaultAsync(a => a.Id == alertId && a.UserId == userId);
        if (alert is null)
        {
            return Result<StaffAlertTargetDto>.Failure(CommonErrors.NotFound);
        }

        var wasUnread = alert.ReadAt is null;
        alert.ReadAt ??= _clock.UtcNow;
        await db.SaveChangesAsync();
        if (wasUnread)
        {
            _publisher.ReadChanged(userId);
        }

        StaffAlertTargetDto? target = null;
        if (alert.MaintenanceRecordId is int recordId)
        {
            target = await db.MaintenanceRecords.AnyAsync(m => m.Id == recordId) ? new(StaffAlertTargetType.Maintenance, recordId) : null;
        }
        else if (alert.IncidentId is int incidentId)
        {
            target = await db.Incidents.AnyAsync(i => i.Id == incidentId) ? new(StaffAlertTargetType.Incident, incidentId) : null;
        }
        else if (alert.BookingId is int bookingId)
        {
            target = await db.Bookings.AnyAsync(b => b.Id == bookingId) ? new(StaffAlertTargetType.Booking, bookingId) : null;
        }

        return target is null
            ? Result<StaffAlertTargetDto>.Failure(StaffAlertErrors.TargetGone)
            : Result<StaffAlertTargetDto>.Success(target);
    }

    /// <summary>
    /// "Mark as read" / "Mark as unread" on one alert: the current user's own row only (another user's is "not
    /// found"); a real change tells the user's other tabs. Opening the alert later marks it read again as usual.
    /// </summary>
    public async Task<Result> SetReadAsync(long alertId, bool read)
    {
        if (StaffUserId is not int userId)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var alert = await db.StaffAlerts.SingleOrDefaultAsync(a => a.Id == alertId && a.UserId == userId);
        if (alert is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        if ((alert.ReadAt is not null) == read)
        {
            return Result.Success();
        }

        alert.ReadAt = read ? _clock.UtcNow : null;
        await db.SaveChangesAsync();
        _publisher.ReadChanged(userId);
        return Result.Success();
    }

    public async Task<Result> MarkAllReadAsync()
    {
        if (StaffUserId is not int userId)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var now = _clock.UtcNow;
        var changed = await db.StaffAlerts
            .Where(a => a.UserId == userId && a.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ReadAt, now).SetProperty(a => a.UpdatedAt, now).SetProperty(a => a.UpdatedBy, userId));
        if (changed > 0)
        {
            _publisher.ReadChanged(userId);
        }

        return Result.Success();
    }

    /// <summary>
    /// Worker job (D72): soft-deletes alerts created more than <see cref="RetentionDays"/> days ago, in batches, so the
    /// record of who got each alert and when they read it stays. Returns how many were deleted.
    /// </summary>
    public async Task<int> CleanUpAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var now = _clock.UtcNow;
        var cutoff = now.AddDays(-RetentionDays);
        var total = 0;
        while (true)
        {
            var ids = await db.StaffAlerts
                .Where(a => a.CreatedAt < cutoff)
                .OrderBy(a => a.Id)
                .Select(a => a.Id)
                .Take(CleanupBatch)
                .ToListAsync(cancellationToken);
            if (ids.Count == 0)
            {
                return total;
            }

            total += await db.StaffAlerts
                .Where(a => ids.Contains(a.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.IsDeleted, true).SetProperty(a => a.DeletedAt, now), cancellationToken);
        }
    }

    private static IQueryable<StaffAlertDto> Project(IQueryable<StaffAlert> query) =>
        query.Select(a => new StaffAlertDto(a.Id, a.Kind, a.Number, a.CustomerName, a.CarLabel, a.Plate, a.Amount, a.Count, a.CreatedAt, a.ReadAt != null));
}
