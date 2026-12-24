using CarRental.Core.Common;
using CarRental.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CarRental.Core.Notifications;

/// <summary>
/// Sends pending outbox rows with retry (D33). Called by the web BackgroundService once per cycle in a
/// fresh scope. Logs ids, keys and errors only, never <see cref="Notification.Body"/> or recipients.
/// A transient failure is retried after a backoff up to <see cref="MaxAttempts"/>; a missing sender or a
/// <see cref="PermanentNotificationException"/> fails the row at once. Failed rows wait for an Admin retry.
/// Each row is claimed (saved with its row version) before it is sent, so two overlapping workers never send it twice
/// (D33). A row whose worker died while sending becomes due again after <see cref="ClaimDuration"/>.
/// </summary>
public class NotificationDispatcher
{
    public const int BatchSize = 20;
    public const int MaxAttempts = 5;

    /// <summary>How long a claimed row is left to the worker that is sending it.</summary>
    public static readonly TimeSpan ClaimDuration = TimeSpan.FromMinutes(10);

    /// <summary>Wait before attempt n+1 after n failures.</summary>
    private static readonly TimeSpan[] Backoff =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15),
        TimeSpan.FromMinutes(60),
    ];

    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly IEnumerable<INotificationSender> _senders;
    private readonly IClock _clock;
    private readonly ILogger<NotificationDispatcher> _logger;

    public NotificationDispatcher(
        IDbContextFactory<AppDbContext> contextFactory,
        IEnumerable<INotificationSender> senders,
        IClock clock,
        ILogger<NotificationDispatcher> logger)
    {
        _contextFactory = contextFactory;
        _senders = senders;
        _clock = clock;
        _logger = logger;
    }

    /// <returns>Number of rows processed (sent or failed).</returns>
    public async Task<int> DispatchPendingAsync(CancellationToken cancellationToken)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);

        var now = _clock.UtcNow;
        var batch = await db.Notifications
            .Where(n => n.Status == NotificationStatus.Pending && (n.NextAttemptAt == null || n.NextAttemptAt <= now))
            .OrderBy(n => n.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        foreach (var notification in batch)
        {
            notification.Attempts++;
            notification.NextAttemptAt = _clock.UtcNow.Add(ClaimDuration);
            if (!await TrySaveAsync(db, notification, cancellationToken))
            {
                continue; // another worker has it
            }

            await SendOneAsync(notification, cancellationToken);

            // Not cancellable: once the email is out, a shutdown must not lose the result and send it again.
            await TrySaveAsync(db, notification, CancellationToken.None);
        }

        return batch.Count;
    }

    /// <returns>False when another worker or a staff action changed the row first.</returns>
    private async Task<bool> TrySaveAsync(AppDbContext db, Notification notification, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            _logger.LogInformation("Notification {NotificationId} changed concurrently; skipped", notification.Id);
            db.Entry(notification).State = EntityState.Detached;
            return false;
        }
    }

    private async Task SendOneAsync(Notification notification, CancellationToken cancellationToken)
    {
        var sender = _senders.FirstOrDefault(s => s.Channel == notification.Channel);
        if (sender is null)
        {
            Fail(notification, $"No sender configured for channel {notification.Channel}", final: true);
            return;
        }

        try
        {
            var message = new OutgoingMessage(notification.Recipient, notification.Subject, notification.Body, notification.Language);
            await sender.SendAsync(message, cancellationToken);

            notification.Status = NotificationStatus.Sent;
            notification.SentAt = _clock.UtcNow;
            notification.NextAttemptAt = null;
            notification.Error = null;
            _logger.LogInformation(
                "Notification {NotificationId} ({TemplateKey}) sent on attempt {Attempt}",
                notification.Id, notification.TemplateKey, notification.Attempts);
        }
        catch (PermanentNotificationException ex)
        {
            Fail(notification, $"{ex.GetType().Name}: {ex.Message}", final: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Fail(notification, $"{ex.GetType().Name}: {ex.Message}", final: notification.Attempts >= MaxAttempts);
        }
    }

    private void Fail(Notification notification, string error, bool final)
    {
        notification.Error = error.Length > 2000 ? error[..2000] : error;

        if (final)
        {
            notification.Status = NotificationStatus.Failed;
            notification.NextAttemptAt = null;
        }
        else
        {
            var wait = Backoff[Math.Min(notification.Attempts - 1, Backoff.Length - 1)];
            notification.NextAttemptAt = _clock.UtcNow.Add(wait);
        }

        _logger.LogWarning(
            "Notification {NotificationId} ({TemplateKey}) attempt {Attempt} failed{Final}: {Error}",
            notification.Id, notification.TemplateKey, notification.Attempts, final ? " permanently" : string.Empty, notification.Error);
    }
}
