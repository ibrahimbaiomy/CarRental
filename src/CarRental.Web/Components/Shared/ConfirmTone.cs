namespace CarRental.Web.Components.Shared;

/// <summary>Look of a <see cref="ConfirmDialog"/> (UI guidelines §6).</summary>
public enum ConfirmTone
{
    /// <summary>Destructive: delete, deactivate, cancel, blacklist. Red button, warning triangle.</summary>
    Danger,

    /// <summary>Everything else: close, reactivate, change status. Primary button.</summary>
    Primary,
}
