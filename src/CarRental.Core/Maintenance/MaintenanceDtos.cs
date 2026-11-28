using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Common.Validation;

namespace CarRental.Core.Maintenance;

public static class MaintenanceErrors
{
    public const string CarNotFound = "Maintenance.CarNotFound";
    public const string EndNotAfterStart = "Maintenance.EndNotAfterStart";
    public const string OverlapsBookings = "Maintenance.OverlapsBookings";
    public const string AlreadyClosed = "Maintenance.AlreadyClosed";
    public const string CloseBeforeStart = "Maintenance.CloseBeforeStart";
}

public sealed class MaintenanceFilterDto
{
    /// <summary>Plate, make or model.</summary>
    public string? Search { get; set; }

    public bool OpenOnly { get; set; }

    public PageRequest Page { get; set; } = new();
}

public sealed record MaintenanceListDto(
    int Id,
    string CarName,
    string PlateNumber,
    MaintenanceType Type,
    DateTimeOffset StartDate,
    DateTimeOffset? EndDate,
    decimal? Cost,
    string? Notes,
    byte[] RowVersion);

/// <summary>Create / edit form. Times are company-local wall-clock times (D52).</summary>
public class MaintenanceEditDto
{
    /// <summary>0 for a new record.</summary>
    public int Id { get; set; }

    /// <summary>Chosen on create only; an existing record keeps its car.</summary>
    public int CarId { get; set; }

    public MaintenanceType Type { get; set; } = MaintenanceType.Service;

    public DateTime StartLocal { get; set; }

    /// <summary>Empty = open record.</summary>
    public DateTime? EndLocal { get; set; }

    [RangeField(0d, 10_000_000d)]
    public decimal? Cost { get; set; }

    [TextLength(2000)]
    public string? Notes { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

public sealed record MaintenanceDetailsDto(
    MaintenanceEditDto Form,
    string CarName,
    string PlateNumber,
    bool IsOpen,
    IReadOnlyList<AttachmentDto> Files);

public sealed record MaintenanceCarOptionDto(int Id, string Make, string Model, int Year, string PlateNumber);
