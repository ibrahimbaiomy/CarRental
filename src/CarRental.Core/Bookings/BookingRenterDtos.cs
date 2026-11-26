using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Fleet;
using CarRental.Core.Settings;

namespace CarRental.Core.Bookings;

/// <summary>A car free for the searched dates with the total for those dates (no driver; D1 search).</summary>
public sealed record CarOfferDto(PublicCarDto Car, int RentalDays, decimal Subtotal, decimal TaxAmount, decimal TotalAmount);

/// <summary>The cancellation policy that would be saved on a new booking (D11, D24).</summary>
public sealed record CancellationPolicyDto(CancellationFeeMode Mode, decimal Value, int FreeHours, bool Taxable, decimal TaxPercent);

/// <summary>What the renter sees before sending the request. Values come from current settings (D11).</summary>
public sealed record BookingReviewDto(
    PublicCarDto Car,
    DateTimeOffset PickupDate,
    DateTimeOffset ReturnDate,
    BookingQuoteDto Quote,
    bool DriverOffered,
    decimal DriverDailyFee,
    CancellationPolicyDto Policy,
    LicenseStatusDto License,
    bool PaysOnlineBeforeConfirmation,
    int PendingExpiryMinutes);

/// <summary>One of the renter's own bookings (D14). Cancel follows D24: Pending any time, Confirmed until pickup.</summary>
public sealed record MyBookingDto(
    int Id,
    string Number,
    BookingStatus Status,
    bool IsLapsed,
    string CarName,
    string? ThumbnailPath,
    DateTimeOffset PickupDate,
    DateTimeOffset ReturnDate,
    int RentalDays,
    bool WithDriver,
    decimal Subtotal,
    decimal TaxAmount,
    decimal TotalAmount,
    decimal DepositAmount,
    CancellationPolicyDto Policy,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? CancelledAt,
    decimal? CancellationFeeTotal,
    bool CanCancel,
    byte[] RowVersion);
