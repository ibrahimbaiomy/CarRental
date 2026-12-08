using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Fleet;

namespace CarRental.Core.Incidents;

public enum IncidentSeverity
{
    Low,
    Medium,
    High,
}

/// <summary>Open → UnderReview → Closed, or Open → Closed; Closed is final (D59).</summary>
public enum IncidentStatus
{
    Open,
    UnderReview,
    Closed,
}

/// <summary>
/// An incident report for a car (accident, damage, theft...), optionally linked to the rental it happened
/// in (D59). Information only: it never blocks the car by itself; staff may open a Repair maintenance
/// record from it (D31). Files (photos, police report) are private <c>Attachment</c> rows (D12).
/// </summary>
public class Incident : BaseEntity<int>
{
    /// <summary>INC-{company-local year}-{000000} from a sequence (D29).</summary>
    public string Number { get; set; } = string.Empty;

    public int CarId { get; set; }

    public Car? Car { get; set; }

    /// <summary>A PickedUp or Completed booking of the same car, or none.</summary>
    public int? BookingId { get; set; }

    public Booking? Booking { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    private string? _location;

    public string? Location
    {
        get => _location;
        set
        {
            _location = value;
            SearchLocation = CarRental.Core.Common.ArabicSearch.Normalize(value);
        }
    }

    /// <summary>Search key of <see cref="Location"/> (empty when there is none) (D68, <see cref="CarRental.Core.Common.ArabicSearch"/>), kept in step by the setter.</summary>
    public string SearchLocation { get; private set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public IncidentSeverity Severity { get; set; }

    public IncidentStatus Status { get; set; }

    /// <summary>Optional, information only; never invoiced.</summary>
    public decimal? EstimatedCost { get; set; }

    public string? PoliceReportNumber { get; set; }

    /// <summary>Set when the incident is closed.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>The Repair record opened from this incident, if any (at most one).</summary>
    public int? MaintenanceRecordId { get; set; }
}
