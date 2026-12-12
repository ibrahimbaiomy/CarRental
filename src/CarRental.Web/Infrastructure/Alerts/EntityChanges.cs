namespace CarRental.Web.Infrastructure.Alerts;

/// <summary>What changed in a popup opened over another page (kind only, no ids, D48).</summary>
[Flags]
public enum ChangedKinds
{
    None = 0,
    Booking = 1,
    Incident = 2,
    Maintenance = 4,
}

/// <summary>
/// Per circuit (D72): the layout-hosted alert popups say what kind of record they changed, and the open list or
/// dashboard behind them reloads its current page (<c>ReloadOn</c>). Pages that host their own popups reload themselves.
/// </summary>
public sealed class EntityChanges
{
    /// <summary>Raised on the circuit's renderer thread; listeners reload with InvokeAsync.</summary>
    public event Func<ChangedKinds, Task>? Changed;

    public async Task RaiseAsync(ChangedKinds kinds)
    {
        if (Changed is not { } changed)
        {
            return;
        }

        foreach (var handler in changed.GetInvocationList().Cast<Func<ChangedKinds, Task>>())
        {
            await handler(kinds);
        }
    }
}
