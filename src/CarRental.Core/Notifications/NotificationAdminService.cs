using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Notifications;

/// <summary>Error codes of the notifications screen (localized as <c>Error.{Code}</c>).</summary>
public static class NotificationErrors
{
    public const string NotFailed = "Notifications.NotFailed";
}

/// <summary>
/// Admin view of the outbox (D33, Instructions §5): list with filters, counts, and retry of a failed row.
/// The body is never read here (it may carry confirmation or reset links). Admin only, checked in every method.
/// </summary>
public class NotificationAdminService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public NotificationAdminService(IDbContextFactory<AppDbContext> contextFactory, ICurrentUser currentUser, IClock clock)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _clock = clock;
    }

    private bool IsAdmin => _currentUser.IsInRole(AppRoles.Admin);

    /// <summary>Newest first, filtered by status, template key, recipient or subject and company-local created day.</summary>
    public async Task<Result<PagedResult<NotificationListDto>>> ListAsync(NotificationFilterDto filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!IsAdmin)
        {
            return Result<PagedResult<NotificationListDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var query = db.Notifications.AsNoTracking();
        if (filter.Status is { } status)
        {
            query = query.Where(n => n.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(filter.TemplateKey))
        {
            var key = filter.TemplateKey.Trim();
            query = query.Where(n => n.TemplateKey == key);
        }

        if (filter.CreatedFrom is { } from)
        {
            var start = _clock.GetUtcRange(from).StartUtc;
            query = query.Where(n => n.CreatedAt >= start);
        }

        if (filter.CreatedTo is { } to)
        {
            var end = _clock.GetUtcRange(to).EndUtc;
            query = query.Where(n => n.CreatedAt < end);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            var key = ArabicSearch.Normalize(term); // D68
            query = query.Where(n => n.Recipient.Contains(term) || n.SearchSubject.Contains(key));
        }

        return await ListSort.PageAsync(query, filter.Page, n => new NotificationListDto(n.Id, n.CreatedAt, n.Channel, n.TemplateKey, n.Language, n.Recipient, n.Subject,
            n.Status, n.Attempts, n.NextAttemptAt, n.SentAt, n.Error, n.IsDemoSeed, n.RowVersion));
    }

    /// <summary>Sortable columns of the email log (D69); newest created first by default (UI guidelines §5).</summary>
    public static SortMap<Notification> ListSort { get; } =
        new SortMap<Notification>(q => q.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id), q => q.ThenByDescending(n => n.Id))
            .Add("created", n => n.CreatedAt)
            .Add("template", n => n.TemplateKey)
            .Add("recipient", n => n.Recipient)
            .Add("subject", n => n.Subject)
            .Add("status", n => n.Status)
            .Add("attempts", n => n.Attempts);

    public async Task<Result<NotificationCountsDto>> CountsAsync()
    {
        if (!IsAdmin)
        {
            return Result<NotificationCountsDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var counts = await db.Notifications.AsNoTracking()
            .Where(n => n.Status != NotificationStatus.Sent)
            .GroupBy(n => n.Status)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync();

        return new NotificationCountsDto(
            counts.SingleOrDefault(c => c.Key == NotificationStatus.Pending)?.Count ?? 0,
            counts.SingleOrDefault(c => c.Key == NotificationStatus.Failed)?.Count ?? 0);
    }

    /// <summary>
    /// Puts a Failed row back in the queue with its attempts reset, so it gets the full retry schedule again.
    /// Takes the version the screen loaded; a row changed meanwhile is refused (D55 style).
    /// </summary>
    public async Task<Result> RetryAsync(long notificationId, byte[] rowVersion)
    {
        ArgumentNullException.ThrowIfNull(rowVersion);
        if (!IsAdmin)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var notification = await db.Notifications.SingleOrDefaultAsync(n => n.Id == notificationId);
        if (notification is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        if (!notification.RowVersion.AsSpan().SequenceEqual(rowVersion))
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        if (notification.Status != NotificationStatus.Failed)
        {
            return Result.Failure(NotificationErrors.NotFailed);
        }

        db.Entry(notification).Property(n => n.RowVersion).OriginalValue = rowVersion;
        notification.Status = NotificationStatus.Pending;
        notification.Attempts = 0;
        notification.NextAttemptAt = null;

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        return Result.Success();
    }
}
