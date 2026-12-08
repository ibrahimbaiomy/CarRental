namespace BlazorKit.Feedback;

/// <summary>One toast on screen.</summary>
public sealed record Toast(Guid Id, string Text);

/// <summary>
/// Short success messages after a save or an action (scoped: one per circuit). <see cref="ToastHost"/> shows them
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

    public void Show(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        Toast toast;
        lock (_lock)
        {
            toast = _items.FirstOrDefault(t => t.Text == text) ?? new Toast(Guid.NewGuid(), text);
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
            _ = HideLaterAsync(toast.Id, timer.Token);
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

    private async Task HideLaterAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(Duration, cancellationToken);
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
