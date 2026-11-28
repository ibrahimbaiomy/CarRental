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
/// setting or price changes never alter it. Amounts are calculated and stored here; invoices and
/// payments arrive in Session 6. Dates are UTC (D52); rental days are counted on company-local time.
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

    // ---- price snapshot (D11, D25-D27, D40) ----
    public decimal DailyPrice { get; set; }

    public bool WithDriver { get; set; }

    public decimal DriverDailyFee { get; set; }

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

    /// <summary>Status the booking expired from (Pending or Confirmed), set when it expires (D45).</summary>
    public BookingStatus? ExpiredFromStatus { get; set; }

    public BookingSource Source { get; set; }

    /// <summary>Set while a required online payment is awaited (D44, D51); availability ignores the booking after it.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? ConfirmedAt { get; set; }

    /// <summary>When the booking was cancelled or marked no-show.</summary>
    public DateTimeOffset? CancelledAt { get; set; }

    public string? CancellationReason { get; set; }

    /// <summary>Cancellation or no-show fee before tax, calculated once and stored (D24).</summary>
    public decimal? CancellationFeeAmount { get; set; }

    public decimal? CancellationFeeTax { get; set; }

    /// <summary>Part of the fee taken from amounts already paid; 0 until payments exist (Session 6).</summary>
    public decimal CancellationTakenFromPaid { get; set; }

    /// <summary>Amount to refund manually; 0 until payments exist (Session 6).</summary>
    public decimal CancellationRefund { get; set; }

    public string? Notes { get; set; }

    /// <summary>Grace minutes saved at creation; late hours at return use this value (D11, D25).</summary>
    public int GraceMinutes { get; set; }

    /// <summary>Late fee per hour saved at creation (D11, D25).</summary>
    public decimal LateFeePerHour { get; set; }

    /// <summary>Hours late at return (real elapsed time, rounded up), calculated once at return (D25); null before.</summary>
    public int? LateHours { get; set; }

    /// <summary>Late fee before tax, calculated once at return and invoiced in Session 6 (D25); null before.</summary>
    public decimal? LateFeeAmount { get; set; }
}
