using CarRental.Core.Bookings;
using CarRental.Core.Fleet;
using CarRental.Core.Notifications;

namespace CarRental.Web.Infrastructure.Background;

/// <summary>
/// Runs the outbox dispatcher in a loop (D33). Each cycle first marks bookings past their ExpiresAt as
/// Expired (D44, D51), refreshes car statuses (D32) and writes the due reminders (D58), so their emails leave in the same cycle. One DI scope per cycle (D46c); a full batch is followed
/// immediately by the next one, otherwise it waits <c>Notifications:DispatchIntervalSeconds</c>.
/// </summary>
public sealed class NotificationDispatchWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<NotificationDispatchWorker> _logger;
    private readonly TimeSpan _interval;

    public NotificationDispatchWorker(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<NotificationDispatchWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _interval = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("Notifications:DispatchIntervalSeconds", 10)));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var processed = 0;
            try
            {
                await using (var expiryScope = _scopeFactory.CreateAsyncScope())
                {
                    await expiryScope.ServiceProvider.GetRequiredService<BookingService>().ExpireDueAsync(cancellationToken: stoppingToken);

                    // D32: Booked and Maintenance also change with the time of day (and after expiry).
                    await expiryScope.ServiceProvider.GetRequiredService<CarStatusService>().RefreshAllAsync(stoppingToken);

                    // D58: payment-deadline, return and overdue reminders; their emails leave in this cycle.
                    await expiryScope.ServiceProvider.GetRequiredService<BookingReminderService>().SendDueAsync(stoppingToken);
                }

                await using var scope = _scopeFactory.CreateAsyncScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<NotificationDispatcher>();
                processed = await dispatcher.DispatchPendingAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Database down or similar: keep the worker alive and try again next cycle.
                _logger.LogError(ex, "Notification dispatch cycle failed");
            }

            if (processed < NotificationDispatcher.BatchSize)
            {
                try
                {
                    await Task.Delay(_interval, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }
}
