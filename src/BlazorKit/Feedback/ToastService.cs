namespace BlazorKit.Feedback;

/// <summary>How a toast looks: success after a save, info for news such as an alert, warning when something could not be done.</summary>
public enum ToastTone
{
    Success,
    Info,
    Warning,
}

/// <summary>One toast on screen, with an optional action button (for example "Open").</summary>
public sealed record Toast(Guid Id, string Text, ToastTone Tone = ToastTone.Success, string? ActionLabel = null, Func<Task>? Action = null);

/// <summary>
/// Short messages (scoped: one per circuit): success after a save or an action, info or warning with an optional action. <see cref="ToastHost"/> shows them
/// stacked at the top end corner; each hides after <see cref="Duration"/> or with its close button. The same text
/// shown again while still visible restarts its time instead of stacking a copy.
/// </summary>
public sealed class ToastService : IDisposable
{
    private readonly List<Toast> _items = [];
    private readonly Dictionary<Guid, CancellationTokenSource> _timers = [];
    private readonly Lock _lock = new();

    /// <summary>How long a toast stays (about 3 seconds).</summary>
    public TimeSpan Duration { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>The toasts on screen, oldest first.</summary>
    public IReadOnlyList<Toast> Items
    {
        get
        {
            lock (_lock)
            {
                return [.. _items];
            }
        }
    }

    /// <summary>Raised when a toast appears or goes (on any thread: hosts use InvokeAsync).</summary>
    public event Action? Changed;

    public void Show(string text) => Show(text, ToastTone.Success);

    /// <param name="duration">How long it stays; default <see cref="Duration"/>. A toast with an action should stay longer.</param>
    public void Show(string text, ToastTone tone, string? actionLabel = null, Func<Task>? action = null, TimeSpan? duration = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        Toast toast;
        lock (_lock)
        {
            toast = _items.FirstOrDefault(t => t.Text == text) ?? new Toast(Guid.NewGuid(), text, tone, actionLabel, action);
            if (!_items.Contains(toast))
            {
                _items.Add(toast);
            }

            if (_timers.Remove(toast.Id, out var previous))
            {
                previous.Cancel();
                previous.Dispose();
            }

            var timer = new CancellationTokenSource();
            _timers[toast.Id] = timer;
            _ = HideLaterAsync(toast.Id, duration ?? Duration, timer.Token);
        }

        Changed?.Invoke();
    }

    public void Dismiss(Guid id)
    {
        lock (_lock)
        {
            if (_items.RemoveAll(t => t.Id == id) == 0)
            {
                return;
            }

            if (_timers.Remove(id, out var timer))
            {
                timer.Cancel();
                timer.Dispose();
            }
        }

        Changed?.Invoke();
    }

    private async Task HideLaterAsync(Guid id, TimeSpan duration, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(duration, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return; // shown again or closed
        }

        Dismiss(id);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var timer in _timers.Values)
            {
                timer.Cancel();
                timer.Dispose();
            }

            _timers.Clear();
            _items.Clear();
        }
    }
}
