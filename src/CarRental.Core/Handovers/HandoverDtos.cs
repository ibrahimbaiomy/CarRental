using CarRental.Core.Attachments;
using CarRental.Core.Billing;
using CarRental.Core.Common.Validation;

namespace CarRental.Core.Handovers;

public static class HandoverErrors
{
    public const string PickupTooEarly = "Handovers.PickupTooEarly";
    public const string BookingLapsed = "Handovers.BookingLapsed";
    public const string CarStillRented = "Handovers.CarStillRented";
    public const string CarInMaintenance = "Handovers.CarInMaintenance";
    public const string OdometerBelowCurrent = "Handovers.OdometerBelowCurrent";
    public const string OdometerBelowPickup = "Handovers.OdometerBelowPickup";
    public const string ReturnInFuture = "Handovers.ReturnInFuture";
    public const string ReturnBeforePickup = "Handovers.ReturnBeforePickup";
    public const string DamageNotesRequired = "Handovers.DamageNotesRequired";
    public const string TooManyPhotos = "Handovers.TooManyPhotos";
}

/// <summary>Pickup form (D56).</summary>
public class HandoverPickupDto
{
    [RangeField(0, 9_999_999)]
    public int Odometer { get; set; }

    public FuelLevel FuelLevel { get; set; } = FuelLevel.Full;

    /// <summary>Damage already on the car when it is handed over.</summary>
    [TextLength(2000)]
    public string? DamageNotes { get; set; }

    /// <summary>How the deposit is collected (Cash or Card; never online, D40). Ignored when the deposit is 0.</summary>
    public PaymentMethod DepositMethod { get; set; } = PaymentMethod.Cash;
}

/// <summary>Return form (D56). Times are company-local wall-clock times (D52).</summary>
public class HandoverReturnDto
{
    [RangeField(0, 9_999_999)]
    public int Odometer { get; set; }

    public FuelLevel FuelLevel { get; set; } = FuelLevel.Full;

    [TextLength(2000)]
    public string? DamageNotes { get; set; }

    /// <summary>Opens an open Repair maintenance record from the return time (D31); needs damage notes.</summary>
    public bool NeedsRepair { get; set; }

    /// <summary>Empty = now; an earlier time when the return is recorded late. Never in the future.</summary>
    public DateTime? ActualReturnLocal { get; set; }

    /// <summary>Extra charges billed on the rental invoice with the late fee (D39); checked by the service.</summary>
    public List<ExtraChargeDto> ExtraCharges { get; set; } = [];

    /// <summary>D40: the held deposit pays the unpaid invoice amount first; the rest is refunded.</summary>
    public bool ApplyDepositToBalance { get; set; } = true;

    /// <summary>How the deposit remainder is given back (Cash or Card).</summary>
    public PaymentMethod DepositRefundMethod { get; set; } = PaymentMethod.Cash;
}

/// <summary>Late hours and fee for a return at the given time, and the deposit held (D40), from the values saved on the booking (D11, D25).</summary>
public sealed record ReturnPreviewDto(DateTimeOffset ActualReturn, int LateHours, decimal LateFeeAmount, decimal DepositHeld);

public sealed record HandoverDto(
    int Id,
    HandoverType Type,
    int Odometer,
    FuelLevel FuelLevel,
    string? DamageNotes,
    string? HandledByName,
    DateTimeOffset HandledAt,
    bool OpenedMaintenance,
    IReadOnlyList<AttachmentDto> Photos);
