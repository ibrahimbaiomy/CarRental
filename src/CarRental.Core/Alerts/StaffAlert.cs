using CarRental.Core.Common;

namespace CarRental.Core.Alerts;

/// <summary>The six operations events that alert staff in the app (D72), the same as the operations emails.</summary>
public enum StaffAlertKind
{
    BookingCreated,
    BookingPaidAwaitingConfirmation,
    PaymentNeedsRefund,
    BookingOverdue,
    MaintenanceOverlapsBookings,
    IncidentCreated,
}

/// <summary>
/// One in-app alert for one staff user (D72): written with the business change (D33), read state per row. The text is
/// not stored: the values it needs are, and the page shows it from resources in the viewer's language. The target ids
/// never go to the browser (D48). No customer data beyond the name and the booking number.
/// </summary>
public class StaffAlert : BaseEntity<long>
{
    public int UserId { get; set; }

    public StaffAlertKind Kind { get; set; }

    public int? BookingId { get; set; }

    public int? IncidentId { get; set; }

    public int? MaintenanceRecordId { get; set; }

    /// <summary>The booking number, or the incident number for an incident alert.</summary>
    public string? Number { get; set; }

    public string? CustomerName { get; set; }

    /// <summary>Make and model.</summary>
    public string? CarLabel { get; set; }

    /// <summary>The car's plate, shown in its own direction (Arabic letters, Western digits).</summary>
    public string? Plate { get; set; }

    /// <summary>The payment to refund.</summary>
    public decimal? Amount { get; set; }

    /// <summary>How many bookings a maintenance period overlaps.</summary>
    public int? Count { get; set; }

    public DateTimeOffset? ReadAt { get; set; }
}
