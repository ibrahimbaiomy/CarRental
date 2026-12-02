namespace CarRental.Core.Demo;

/// <summary>
/// Marks the demo seed's own async flow (D53), like <see cref="DemoTimeProvider"/> does for time. Emails written
/// inside it are stored as sent without going out (<see cref="Notifications.Notification.IsDemoSeed"/>), so a
/// nightly reset uses no mail quota. Visitor requests and the background worker run in other flows and send
/// their emails as usual.
/// </summary>
public static class DemoSeedScope
{
    private static readonly AsyncLocal<bool> Active = new();

    /// <summary>True inside the demo seed's flow.</summary>
    public static bool IsActive => Active.Value;

    /// <summary>
    /// Synchronous on purpose: the value set here stays for the rest of the caller's async method and everything
    /// it awaits, and never leaks back to the caller's caller.
    /// </summary>
    internal static void Set(bool active) => Active.Value = active;
}
