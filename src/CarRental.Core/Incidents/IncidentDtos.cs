using CarRental.Core.Attachments;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Common.Validation;

namespace CarRental.Core.Incidents;

public static class IncidentErrors
{
    public const string CarNotFound = "Incidents.CarNotFound";
    public const string BookingNotForCar = "Incidents.BookingNotForCar";
    public const string OccurredInFuture = "Incidents.OccurredInFuture";
    public const string DescriptionRequired = "Incidents.DescriptionRequired";
    public const string InvalidCost = "Incidents.InvalidCost";
    public const string Closed = "Incidents.Closed";
    public const string InvalidTransition = "Incidents.InvalidTransition";
    public const string DeleteOnlyOpen = "Incidents.DeleteOnlyOpen";
    public const string TooManyFiles = "Incidents.TooManyFiles";
}

public sealed class IncidentFilterDto
{
    /// <summary>Incident number, plate, make, model or location.</summary>
    public string? Search { get; set; }

    public IncidentStatus? Status { get; set; }

    public IncidentSeverity? Severity { get; set; }

    public PageRequest Page { get; set; } = new();
}

public sealed record IncidentListDto(
    int Id,
    string Number,
    string CarName,
    string PlateNumber,
    string? BookingNumber,
    DateTimeOffset OccurredAt,
    IncidentSeverity Severity,
    IncidentStatus Status,
    string Description,
    bool HasRepairRecord,
    byte[] RowVersion);

/// <summary>Create / edit form. <see cref="OccurredLocal"/> is company-local wall-clock time (D52).</summary>
public class IncidentEditDto
{
    /// <summary>0 for a new incident.</summary>
    public int Id { get; set; }

    /// <summary>Chosen on create only; an existing incident keeps its car.</summary>
    public int CarId { get; set; }

    /// <summary>Optional: a PickedUp or Completed booking of the car.</summary>
    public int? BookingId { get; set; }

    public DateTime OccurredLocal { get; set; }

    public IncidentSeverity Severity { get; set; } = IncidentSeverity.Medium;

    [RequiredField]
    [TextLength(2000)]
    public string? Description { get; set; }

    [TextLength(200)]
    public string? Location { get; set; }

    [TextLength(50)]
    public string? PoliceReportNumber { get; set; }

    [RangeField(0d, 10_000_000d)]
    public decimal? EstimatedCost { get; set; }

    /// <summary>
    /// Opens an open Repair maintenance record from now when the incident has none yet (D59, D31); held
    /// bookings it overlaps are emailed to operations. The screen ticks it for High severity.
    /// </summary>
    public bool OpenRepair { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

public sealed record IncidentDetailsDto(
    IncidentEditDto Form,
    string Number,
    string CarName,
    string PlateNumber,
    string? BookingNumber,
    IncidentStatus Status,
    bool HasRepairRecord,
    IReadOnlyList<AttachmentDto> Files);

public sealed record IncidentCarOptionDto(int Id, string Make, string Model, int Year, string PlateNumber);

/// <summary>
/// A booking an incident can be linked to: PickedUp or Completed, of the chosen car. <see cref="FromUtc"/>
/// and <see cref="ToUtc"/> are the rental period (actual handover times when known) used for the suggestion.
/// </summary>
public sealed record IncidentBookingOptionDto(
    int Id,
    string Number,
    string CustomerName,
    BookingStatus Status,
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc);
