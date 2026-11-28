using CarRental.Core.Bookings;
using CarRental.Core.Common;

namespace CarRental.Core.Handovers;

public enum HandoverType
{
    Pickup,
    Return,
}

public enum FuelLevel
{
    Empty,
    Quarter,
    Half,
    ThreeQuarters,
    Full,
}

/// <summary>
/// The car given to the renter (Pickup) or taken back (Return), D56. One per booking and type; final once
/// saved (photos can still be added). <see cref="HandledAt"/> is the actual pickup or return time; photos
/// are private <c>Attachment</c> rows (D12).
/// </summary>
public class Handover : BaseEntity<int>
{
    public int BookingId { get; set; }

    public Booking? Booking { get; set; }

    public HandoverType Type { get; set; }

    public int Odometer { get; set; }

    public FuelLevel FuelLevel { get; set; }

    public string? DamageNotes { get; set; }

    public int? HandledByUserId { get; set; }

    public DateTimeOffset HandledAt { get; set; }

    /// <summary>Return only: the maintenance record opened because the damage needs repair (D31).</summary>
    public int? MaintenanceRecordId { get; set; }
}
