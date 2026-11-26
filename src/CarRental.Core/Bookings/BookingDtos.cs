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
    decimal DepositAmount);

public sealed record BookingCreatedDto(int Id, string Number);
