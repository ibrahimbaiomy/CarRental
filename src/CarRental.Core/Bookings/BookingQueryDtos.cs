using CarRental.Core.Common;
using CarRental.Core.Common.Validation;

namespace CarRental.Core.Bookings;

/// <summary>Staff booking list filter. Pickup dates are company-local days (D52).</summary>
public sealed class BookingFilterDto
{
    /// <summary>Booking number, customer name or phone, or plate.</summary>
    [TextLength(100)]
    public string? Search { get; set; }

    public BookingStatus? Status { get; set; }

    public DateOnly? PickupFrom { get; set; }

    public DateOnly? PickupTo { get; set; }

    public PageRequest Page { get; set; } = new();
}

/// <summary>
/// One row of the staff list. <see cref="IsLapsed"/>: Pending or Confirmed whose ExpiresAt passed; it no
/// longer holds the car and the expiry job will mark it Expired (D44).
/// </summary>
public sealed record BookingListDto(
    int Id,
    string Number,
    BookingStatus Status,
    bool IsLapsed,
    BookingSource Source,
    string CustomerName,
    string CustomerPhone,
    string CarName,
    string PlateNumber,
    DateTimeOffset PickupDate,
    DateTimeOffset ReturnDate,
    decimal TotalAmount);

/// <summary>What the current user may do with the booking now (the services check again).</summary>
public sealed record BookingActionsDto(
    bool Confirm, bool Cancel, bool NoShow, bool Extend, bool Reassign, bool Pickup = false, bool Return = false, bool Deadline = false,
    bool EditDeliveryAddress = false, bool EditCollectionAddress = false)
{
    public static BookingActionsDto None { get; } = new(false, false, false, false, false);

    public bool Any => Confirm || Cancel || NoShow || Extend || Reassign || Pickup || Return || Deadline;
}

/// <summary>Booking popup content. Times are UTC; screens show them through IClock (D52).</summary>
public sealed class BookingDetailsDto
{
    public int Id { get; init; }

    public string Number { get; init; } = string.Empty;

    public BookingStatus Status { get; init; }

    public BookingStatus? ExpiredFromStatus { get; init; }

    public bool IsLapsed { get; init; }

    public BookingSource Source { get; init; }

    public int CustomerId { get; init; }

    public string CustomerName { get; init; } = string.Empty;

    public string CustomerPhone { get; init; } = string.Empty;

    public string? CustomerEmail { get; init; }

    public int CarId { get; init; }

    public string CarName { get; init; } = string.Empty;

    public string PlateNumber { get; init; } = string.Empty;

    public DateTimeOffset PickupDate { get; init; }

    public DateTimeOffset ReturnDate { get; init; }

    public int RentalDays { get; init; }

    public decimal DailyPrice { get; init; }

    public bool WithDriver { get; init; }

    public decimal DriverDailyFee { get; init; }

    public bool WithDelivery { get; init; }

    public string? DeliveryAddress { get; init; }

    public decimal DeliveryFee { get; init; }

    public bool WithCollection { get; init; }

    public string? CollectionAddress { get; init; }

    public decimal CollectionFee { get; init; }

    public decimal Subtotal { get; init; }

    public decimal TaxPercent { get; init; }

    public decimal TaxAmount { get; init; }

    public decimal TotalAmount { get; init; }

    public decimal DepositAmount { get; init; }

    public Settings.CancellationFeeMode CancellationFeeMode { get; init; }

    public decimal CancellationFeeValue { get; init; }

    public int FreeCancellationHours { get; init; }

    public bool CancellationFeeTaxable { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    public DateTimeOffset? ConfirmedAt { get; init; }

    public DateTimeOffset? CancelledAt { get; init; }

    public string? CancellationReason { get; init; }

    public decimal? CancellationFeeAmount { get; init; }

    public decimal? CancellationFeeTax { get; init; }

    public string? Notes { get; init; }

    /// <summary>The car's current mileage: the lowest odometer a pickup accepts (D56).</summary>
    public int CarMileage { get; init; }

    /// <summary>Grace minutes saved on the booking (D25): no-show timing, extension days and late billing.</summary>
    public int GraceMinutes { get; init; }

    /// <summary>Calculated once at return (D25); null before.</summary>
    public int? LateHours { get; init; }

    public decimal? LateFeeAmount { get; init; }

    public IReadOnlyList<Handovers.HandoverDto> Handovers { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Sent back with every action (D55).</summary>
    public byte[] RowVersion { get; init; } = [];

    public BookingActionsDto Actions { get; init; } = BookingActionsDto.None;
}

/// <summary>A car that is bookable and free for the asked dates when the list was made (no lock).</summary>
public sealed record AvailableCarDto(
    int Id,
    string Make,
    string Model,
    int Year,
    string PlateNumber,
    string CategoryNameAr,
    string CategoryNameEn,
    decimal DailyPrice,
    decimal DepositAmount);

/// <summary>Values the booking form needs from settings (Reception cannot open the settings screen).</summary>
public sealed record BookingFormOptionsDto(bool DriverEnabled, decimal DriverDailyFee, int TimeStepMinutes,
    bool DeliveryEnabled = false, decimal DeliveryFee = 0m, decimal CollectionFee = 0m);
