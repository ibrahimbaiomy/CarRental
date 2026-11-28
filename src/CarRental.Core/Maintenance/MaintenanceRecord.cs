using CarRental.Core.Common;
using CarRental.Core.Fleet;

namespace CarRental.Core.Maintenance;

public enum MaintenanceType
{
    Service,
    Repair,
    Inspection,
    Other,
}

/// <summary>
/// A period when a car is in maintenance (D31, D32). It blocks bookings from <see cref="StartDate"/> to
/// <see cref="EndDate"/> plus the turnaround (D41); an open record (no end date) blocks from its start
/// until it is closed. Files are private <c>Attachment</c> rows (D12).
/// </summary>
public class MaintenanceRecord : BaseEntity<int>
{
    public int CarId { get; set; }

    public Car? Car { get; set; }

    public MaintenanceType Type { get; set; }

    public DateTimeOffset StartDate { get; set; }

    /// <summary>Null while the record is open.</summary>
    public DateTimeOffset? EndDate { get; set; }

    /// <summary>Optional, never invoiced.</summary>
    public decimal? Cost { get; set; }

    public string? Notes { get; set; }
}
