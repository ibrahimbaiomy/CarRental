using System.Collections.Concurrent;
using CarRental.Core.Alerts;

namespace CarRental.Web.Infrastructure.Alerts;

/// <summary>What a staff screen is told: new alerts (by id) or only that its read state changed in another tab.</summary>
public sealed record StaffAlertSignal(IReadOnlyList<long> NewAlertIds);

/// <summary>
/// In-process alert publisher (D72; one server per deployment, D19): routes each committed alert to the open staff
/// circuits of its user only, every tab of that user included. The bell subscribes when its circuit starts and the
/// subscription ends with it. A failing subscriber is logged and never stops the others or the caller.
/// </summary>
public sealed class StaffAlertHub : IStaffAlertPublisher
{
    private readonly ConcurrentDictionary<int, ConcurrentDictionary<Guid, Func<StaffAlertSignal, Task>>> _subscribers = new();
    private readonly ILogger<StaffAlertHub> _logger;

    public StaffAlertHub(ILogger<StaffAlertHub> logger)
    {
        _logger = logger;
    }

    /// <summary>Listens for one user's alerts until the returned handle is disposed.</summary>
    public IDisposable Subscribe(int userId, Func<StaffAlertSignal, Task> onSignal)
    {
        ArgumentNullException.ThrowIfNull(onSignal);
        var key = Guid.NewGuid();
        _subscribers.GetOrAdd(userId, _ => new ConcurrentDictionary<Guid, Func<StaffAlertSignal, Task>>())[key] = onSignal;
        return new Subscription(this, userId, key);
    }

    /// <summary>How many screens listen for the user (tests).</summary>
    public int SubscriberCount(int userId) => _subscribers.TryGetValue(userId, out var set) ? set.Count : 0;

    public void Posted(IReadOnlyList<StaffAlertPosted> alerts)
    {
        foreach (var group in alerts.GroupBy(a => a.UserId))
        {
            Send(group.Key, new StaffAlertSignal(group.Select(a => a.AlertId).ToList()));
        }
    }

    public void ReadChanged(int userId) => Send(userId, new StaffAlertSignal([]));

    private void Send(int userId, StaffAlertSignal signal)
    {
        if (!_subscribers.TryGetValue(userId, out var set))
        {
            return;
        }

        foreach (var onSignal in set.Values)
        {
            _ = RunAsync(onSignal, signal);
        }
    }

    private async Task RunAsync(Func<StaffAlertSignal, Task> onSignal, StaffAlertSignal signal)
    {
        try
        {
            await onSignal(signal);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "A staff screen could not take an alert signal.");
        }
    }

    private void Unsubscribe(int userId, Guid key)
    {
        if (_subscribers.TryGetValue(userId, out var set))
        {
            set.TryRemove(key, out _);
            if (set.IsEmpty)
            {
                _subscribers.TryRemove(new KeyValuePair<int, ConcurrentDictionary<Guid, Func<StaffAlertSignal, Task>>>(userId, set));
            }
        }
    }

    private sealed class Subscription(StaffAlertHub hub, int userId, Guid key) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                hub.Unsubscribe(userId, key);
            }
        }
    }
}
