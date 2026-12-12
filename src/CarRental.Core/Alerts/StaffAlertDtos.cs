namespace CarRental.Core.Alerts;

/// <summary>One alert for the bell and the alerts list; the page writes the text from these values (D72).</summary>
public sealed record StaffAlertDto(
    long Id,
    StaffAlertKind Kind,
    string? Number,
    string? CustomerName,
    string? CarLabel,
    string? Plate,
    decimal? Amount,
    int? Count,
    DateTimeOffset CreatedAt,
    bool IsRead);

/// <summary>Filter for the alerts list (newest first, D69).</summary>
public sealed class StaffAlertFilterDto
{
    public bool UnreadOnly { get; set; }

    public Common.PageRequest Page { get; set; } = new();
}

public enum StaffAlertTargetType
{
    Booking,
    Incident,
    Maintenance,
}

/// <summary>What an alert opens. The id stays in the server-side component state, never in a URL or the markup (D48).</summary>
public sealed record StaffAlertTargetDto(StaffAlertTargetType Type, int Id);
