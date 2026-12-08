using CarRental.Core.Common.Validation;

namespace CarRental.Core.Bookings;

/// <summary>New booking. Times are company-local wall-clock values as entered (D52).</summary>
public class BookingRequestDto
{
    [RangeField(1, int.MaxValue)]
    public int CarId { get; set; }

    /// <summary>Staff bookings only; a renter always books for their own customer record (D14).</summary>
    public int CustomerId { get; set; }

    public DateTime PickupLocal { get; set; }

    public DateTime ReturnLocal { get; set; }

    public bool WithDriver { get; set; }

    /// <summary>D66: delivered to <see cref="DeliveryAddress"/> at pickup (required when chosen).</summary>
    public bool WithDelivery { get; set; }

    [TextLength(BookingRules.AddressMaxLength)]
    public string? DeliveryAddress { get; set; }

    /// <summary>D66: collected from <see cref="CollectionAddress"/> at return (required when chosen).</summary>
    public bool WithCollection { get; set; }

    [TextLength(BookingRules.AddressMaxLength)]
    public string? CollectionAddress { get; set; }

    /// <summary>
    /// Staff only: create the booking already Confirmed. The confirm rules (D16, D31) apply; if any
    /// fails, nothing is created and the errors are returned. Ignored for renters.
    /// </summary>
    public bool ConfirmNow { get; set; }

    [TextLength(2000)]
    public string? Notes { get; set; }
}

/// <summary>Price shown before booking (D11 values that would be saved).</summary>
public sealed record BookingQuoteDto(
    int RentalDays,
    decimal DailyPrice,
    decimal DriverDailyFee,
    decimal Subtotal,
    decimal TaxPercent,
    decimal TaxAmount,
    decimal TotalAmount,
    decimal DepositAmount,
    decimal DeliveryFee = 0m,
    decimal CollectionFee = 0m);

public sealed record BookingCreatedDto(int Id, string Number);
