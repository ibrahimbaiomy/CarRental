using System.Data.Common;
using System.Runtime.CompilerServices;
using CarRental.Core.Alerts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace CarRental.Core.Data.Interceptors;

/// <summary>
/// Hands new <see cref="StaffAlert"/> rows to the <see cref="IStaffAlertPublisher"/> once they are committed (D72), so
/// no business method has to remember to publish: after the save when there is no explicit transaction, after the
/// commit when there is one. A failed save or a rollback publishes nothing; a failing publisher is logged and never
/// reaches the caller (the change is already committed). Singleton: the per-context state lives in a weak table.
/// </summary>
public sealed class StaffAlertPublishInterceptor : SaveChangesInterceptor, IDbTransactionInterceptor
{
    private sealed class Pending
    {
        /// <summary>Added in the save under way.</summary>
        public List<StaffAlert> Saving { get; } = [];

        /// <summary>Saved inside a transaction that has not committed yet.</summary>
        public List<StaffAlert> Saved { get; } = [];
    }

    private readonly ConditionalWeakTable<DbContext, Pending> _pending = new();
    private readonly IStaffAlertPublisher _publisher;
    private readonly ILogger<StaffAlertPublishInterceptor> _logger;

    public StaffAlertPublishInterceptor(IStaffAlertPublisher publisher, ILogger<StaffAlertPublishInterceptor> logger)
    {
        _publisher = publisher;
        _logger = logger;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Collect(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Collect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Saved(eventData.Context);
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Saved(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => Failed(eventData.Context);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Failed(eventData.Context);
        return Task.CompletedTask;
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => Committed(eventData.Context);

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Committed(eventData.Context);
        return Task.CompletedTask;
    }

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => Discard(eventData.Context);

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Discard(eventData.Context);
        return Task.CompletedTask;
    }

    private void Collect(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var added = context.ChangeTracker.Entries<StaffAlert>()
            .Where(e => e.State == EntityState.Added)
            .Select(e => e.Entity)
            .ToList();
        if (added.Count > 0)
        {
            var pending = _pending.GetOrCreateValue(context);
            pending.Saving.Clear();
            pending.Saving.AddRange(added);
        }
    }

    private void Saved(DbContext? context)
    {
        if (context is null || !_pending.TryGetValue(context, out var pending) || pending.Saving.Count == 0)
        {
            return;
        }

        pending.Saved.AddRange(pending.Saving);
        pending.Saving.Clear();
        if (context.Database.CurrentTransaction is null)
        {
            Publish(pending);
        }
    }

    private void Failed(DbContext? context)
    {
        if (context is not null && _pending.TryGetValue(context, out var pending))
        {
            pending.Saving.Clear();
        }
    }

    private void Committed(DbContext? context)
    {
        if (context is not null && _pending.TryGetValue(context, out var pending))
        {
            Publish(pending);
        }
    }

    private void Discard(DbContext? context)
    {
        if (context is not null && _pending.TryGetValue(context, out var pending))
        {
            pending.Saving.Clear();
            pending.Saved.Clear();
        }
    }

    private void Publish(Pending pending)
    {
        if (pending.Saved.Count == 0)
        {
            return;
        }

        var posted = pending.Saved.Select(a => new StaffAlertPosted(a.UserId, a.Id)).ToList();
        pending.Saved.Clear();
        try
        {
            _publisher.Posted(posted);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Publishing {Count} staff alerts failed; they are saved and show on the next load.", posted.Count);
        }
    }

    // The other transaction events keep the interface's default (nothing).
    public void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData) => Discard(eventData.Context);

    public Task TransactionFailedAsync(DbTransaction transaction, TransactionErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Discard(eventData.Context);
        return Task.CompletedTask;
    }
}
