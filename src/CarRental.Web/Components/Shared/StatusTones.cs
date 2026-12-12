using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Fleet;
using CarRental.Core.Incidents;
using CarRental.Core.Notifications;

namespace CarRental.Web.Components.Shared;

/// <summary>What a status means, which decides its colour (UI guidelines §2).</summary>
public enum StatusTone
{
    /// <summary>Ended, no effect, archived.</summary>
    Neutral,

    /// <summary>Agreed or scheduled, not started.</summary>
    Info,

    /// <summary>In progress: the car is with the customer.</summary>
    Accent,

    /// <summary>Done or ready.</summary>
    Success,

    /// <summary>Waiting for someone to act.</summary>
    Warning,

    /// <summary>A problem that needs attention.</summary>
    Error,

    /// <summary>A label that is not a status (category, payment method, "Edited").</summary>
    Ghost,
}

/// <summary>
/// The one status-colour map of the app (UI guidelines §2). Every value is listed: a new enum value fails
/// <c>StatusTonesTests</c> until it is placed here. Classes are written whole so Tailwind finds them (§1.6).
/// </summary>
public static class StatusTones
{
    public static StatusTone For(BookingStatus status) => status switch
    {
        BookingStatus.Pending => StatusTone.Warning,
        BookingStatus.Confirmed => StatusTone.Info,
        BookingStatus.PickedUp => StatusTone.Accent,
        BookingStatus.Completed => StatusTone.Success,
        BookingStatus.NoShow => StatusTone.Error,
        BookingStatus.Cancelled => StatusTone.Neutral,
        BookingStatus.Expired => StatusTone.Neutral,
        _ => throw Unknown(status),
    };

    public static StatusTone For(CarStatus status) => status switch
    {
        CarStatus.Available => StatusTone.Success,
        CarStatus.Booked => StatusTone.Info,
        CarStatus.Rented => StatusTone.Accent,
        CarStatus.Maintenance => StatusTone.Warning,
        CarStatus.OutOfService => StatusTone.Error,
        _ => throw Unknown(status),
    };

    public static StatusTone For(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Issued => StatusTone.Info,
        InvoiceStatus.PartiallyPaid => StatusTone.Warning,
        InvoiceStatus.Paid => StatusTone.Success,
        InvoiceStatus.Void => StatusTone.Neutral,
        _ => throw Unknown(status),
    };

    public static StatusTone For(PaymentStatus status) => status switch
    {
        PaymentStatus.Pending => StatusTone.Warning,
        PaymentStatus.Succeeded => StatusTone.Success,
        PaymentStatus.Failed => StatusTone.Error,
        PaymentStatus.Refunded => StatusTone.Neutral,
        _ => throw Unknown(status),
    };

    public static StatusTone For(IncidentStatus status) => status switch
    {
        IncidentStatus.Open => StatusTone.Warning,
        IncidentStatus.UnderReview => StatusTone.Info,
        IncidentStatus.Closed => StatusTone.Neutral,
        _ => throw Unknown(status),
    };

    public static StatusTone For(IncidentSeverity severity) => severity switch
    {
        IncidentSeverity.Low => StatusTone.Neutral,
        IncidentSeverity.Medium => StatusTone.Warning,
        IncidentSeverity.High => StatusTone.Error,
        _ => throw Unknown(severity),
    };

    public static StatusTone For(NotificationStatus status) => status switch
    {
        NotificationStatus.Pending => StatusTone.Info,
        NotificationStatus.Sent => StatusTone.Success,
        NotificationStatus.Failed => StatusTone.Error,
        _ => throw Unknown(status),
    };

    /// <summary>daisyUI badge classes of a tone: soft fill for statuses, ghost for plain labels.</summary>
    public static string BadgeClass(StatusTone tone, bool outline = false) => (tone, outline) switch
    {
        (StatusTone.Ghost, _) => "badge-ghost",
        (StatusTone.Info, false) => "badge-soft badge-info",
        (StatusTone.Accent, false) => "badge-soft badge-accent",
        (StatusTone.Success, false) => "badge-soft badge-success",
        (StatusTone.Warning, false) => "badge-soft badge-warning",
        (StatusTone.Error, false) => "badge-soft badge-error",
        (StatusTone.Neutral, false) => "badge-soft badge-neutral",
        (StatusTone.Info, true) => "badge-outline badge-info",
        (StatusTone.Accent, true) => "badge-outline badge-accent",
        (StatusTone.Success, true) => "badge-outline badge-success",
        (StatusTone.Warning, true) => "badge-outline badge-warning",
        (StatusTone.Error, true) => "badge-outline badge-error",
        _ => "badge-outline badge-neutral",
    };

    /// <summary>The tone as a solid fill: segments of the dashboard's fleet bar and legend dots.</summary>
    public static string FillClass(StatusTone tone) => tone switch
    {
        StatusTone.Info => "bg-info",
        StatusTone.Accent => "bg-accent",
        StatusTone.Success => "bg-success",
        StatusTone.Warning => "bg-warning",
        StatusTone.Error => "bg-error",
        _ => "bg-neutral",
    };

    private static ArgumentOutOfRangeException Unknown<T>(T value) =>
        new(nameof(value), value, $"No status tone for {typeof(T).Name}.{value} (UI guidelines §2).");
}
