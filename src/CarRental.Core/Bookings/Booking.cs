using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Fleet;
using CarRental.Core.Settings;

namespace CarRental.Core.Bookings;

/// <summary>Booking lifecycle (D30). Transitions are enforced in the booking services only.</summary>
public enum BookingStatus
{
    Pending,
    Confirmed,
    PickedUp,
    Completed,
    Cancelled,
    NoShow,
    Expired,
}

public enum BookingSource
{
    Website,
    Staff,
}

/// <summary>
/// A rental. Prices, deposit, tax and the cancellation policy are copied at creation (D11) so later
/// setting or price changes never alter it. Amounts are calculated and stored here and billed through
/// invoices (D39). Dates are UTC (D52); rental days are counted on company-local time.
/// </summary>
public class Booking : BaseEntity<int>
{
    /// <summary>"BK-2026-000123" (D29).</summary>
    public string Number { get; set; } = string.Empty;

    public int CustomerId { get; set; }

    public Customer? Customer { get; set; }

    public int CarId { get; set; }

    public Car? Car { get; set; }

    public DateTimeOffset PickupDate { get; set; }

    public DateTimeOffset ReturnDate { get; set; }

    // ---- price snapshot (D11, D25, D16, D39, D40) ----
    public decimal DailyPrice { get; set; }

    public bool WithDriver { get; set; }

    public decimal DriverDailyFee { get; set; }

    /// <summary>D66: the car is brought to <see cref="DeliveryAddress"/> at pickup, for <see cref="DeliveryFee"/> (saved, D11).</summary>
    public bool WithDelivery { get; set; }

    public string? DeliveryAddress { get; set; }

    public decimal DeliveryFee { get; set; }

    /// <summary>D66: the car is collected from <see cref="CollectionAddress"/> at return, for <see cref="CollectionFee"/> (saved, D11).</summary>
    public bool WithCollection { get; set; }

    public string? CollectionAddress { get; set; }

    public decimal CollectionFee { get; set; }

    /// <summary>The trip fees inside <see cref="Subtotal"/> (D66); percentage fees and per-day prices leave them out.</summary>
    public decimal TripFees => DeliveryFee + CollectionFee;

    public int RentalDays { get; set; }

    /// <summary>RentalDays × (DailyPrice + DriverDailyFee when WithDriver).</summary>
    public decimal Subtotal { get; set; }

    public decimal TaxPercent { get; set; }

    public decimal TaxAmount { get; set; }

    /// <summary>Subtotal + TaxAmount; never includes the deposit (D40).</summary>
    public decimal TotalAmount { get; set; }

    /// <summary>Held security deposit from the car's category, collected at pickup (D40).</summary>
    public decimal DepositAmount { get; set; }

    // ---- cancellation policy snapshot (D11, D24) ----
    public CancellationFeeMode CancellationFeeMode { get; set; }

    public decimal CancellationFeeValue { get; set; }

    public int FreeCancellationHours { get; set; }

    public bool CancellationFeeTaxable { get; set; }

    // ---- status ----
    public BookingStatus Status { get; set; } = BookingStatus.Pending;

    /// <summary>Status the booking expired from (Pending or Confirmed), set when it expires (D34).</summary>
    public BookingStatus? ExpiredFromStatus { get; set; }

    public BookingSource Source { get; set; }

    /// <summary>Set while a required online payment is awaited (D44); availability ignores the booking after it.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? ConfirmedAt { get; set; }

    /// <summary>When the booking was cancelled or marked no-show.</summary>
    public DateTimeOffset? CancelledAt { get; set; }

    public string? CancellationReason { get; set; }

    /// <summary>Cancellation or no-show fee before tax, calculated once and stored (D24).</summary>
    public decimal? CancellationFeeAmount { get; set; }

    public decimal? CancellationFeeTax { get; set; }

    /// <summary>Part of the fee (with tax) taken from the amounts already paid, stored at cancellation (D24).</summary>
    public decimal CancellationTakenFromPaid { get; set; }

    /// <summary>Paid amount left after the fee, to refund manually; stored at cancellation (D24).</summary>
    public decimal CancellationRefund { get; set; }

    public string? Notes { get; set; }

    /// <summary>Grace minutes saved at creation; late hours at return use this value (D11, D25).</summary>
    public int GraceMinutes { get; set; }

    /// <summary>Late fee per hour saved at creation (D11, D25).</summary>
    public decimal LateFeePerHour { get; set; }

    /// <summary>Hours late at return (real elapsed time, rounded up), calculated once at return (D25); null before.</summary>
    public int? LateHours { get; set; }

    /// <summary>Late fee before tax, calculated once at return and billed on the rental invoice (D25, D39); null before.</summary>
    public decimal? LateFeeAmount { get; set; }
}
