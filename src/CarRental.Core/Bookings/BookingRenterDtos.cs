using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Fleet;
using CarRental.Core.Settings;

namespace CarRental.Core.Bookings;

/// <summary>Order of the public car list (D1): renters choose it; cheapest first unless they do.</summary>
public enum CarSearchSort
{
    PriceLowToHigh,
    PriceHighToLow,
    Newest,
}

/// <summary>
/// Public car search (D1): every filter is optional. Category, make and model take several values (any of
/// them matches; empty = all). Models that do not belong to the selected makes are dropped. Pickup and
/// return are company-local times and go together: with both, only cars free for those dates are listed,
/// with the total for that period.
/// </summary>
public sealed class CarSearchDto
{
    /// <summary>Category slugs (D48), not ids.</summary>
    public IReadOnlyList<string> Categories { get; set; } = [];

    public IReadOnlyList<string> Makes { get; set; } = [];

    public IReadOnlyList<string> Models { get; set; } = [];

    public int? YearFrom { get; set; }

    public int? YearTo { get; set; }

    public CarColor? Color { get; set; }

    public int? MileageFrom { get; set; }

    public int? MileageTo { get; set; }

    public decimal? PriceFrom { get; set; }

    public decimal? PriceTo { get; set; }

    public DateTime? PickupLocal { get; set; }

    public DateTime? ReturnLocal { get; set; }

    public int Page { get; set; } = 1;

    public CarSearchSort Sort { get; set; }

    public bool HasDates => PickupLocal is not null && ReturnLocal is not null;
}

/// <summary>
/// One car in the public search. Without dates only the daily price is known (period fields null); with
/// dates the car is free for them and the total is for that period (no driver).
/// </summary>
public sealed record CarOfferDto(PublicCarDto Car, int? RentalDays, decimal? Subtotal, decimal? TaxAmount, decimal? TotalAmount);

/// <summary>
/// A time when the car is taken, in company-local time, turnaround included on both sides (D41): a new
/// booking may return at <see cref="FromLocal"/> or pick up at <see cref="ToLocal"/>, not in between.
/// No booking or customer data (D14).
/// </summary>
public sealed record BusyPeriodDto(DateTime FromLocal, DateTime ToLocal);

/// <summary>The cancellation policy that would be saved on a new booking (D11, D24).</summary>
public sealed record CancellationPolicyDto(CancellationFeeMode Mode, decimal Value, int FreeHours, bool Taxable, decimal TaxPercent);

/// <summary>
/// The booking page before sending (anyone may look; only a renter can send, D1). Values come from current settings (D11). The dates are
/// editable on the page: <see cref="Quote"/> is null until both dates are chosen and valid, and
/// <see cref="DateErrors"/> says why they are not (limits, D42, or a conflict, D31). <see cref="DriverForced"/>: the
/// licence would block the rental, so the driver is included and cannot be removed (D26). <see cref="License"/> is the
/// signed-in renter's licence status, null for visitors and staff (no customer record to check).
/// </summary>
public sealed record BookingReviewDto(
    PublicCarDto Car,
    BookingQuoteDto? Quote,
    IReadOnlyList<Error> DateErrors,
    IReadOnlyList<BusyPeriodDto> BusyPeriods,
    bool DriverOffered,
    bool DriverForced,
    decimal DriverDailyFee,
    CancellationPolicyDto Policy,
    LicenseStatusDto? License,
    bool PaysOnlineBeforeConfirmation,
    int PendingExpiryMinutes,
    DeliveryOfferDto Delivery,
    IReadOnlyList<CarPhotoDto> Photos,
    BookingTermsDto Terms);

/// <summary>One photo of the car, primary first then in the staff's order.</summary>
public sealed record CarPhotoDto(string Path, string ThumbnailPath);

/// <summary>
/// What the "Before you rent" card and the contact button need: how confirmation works (D23), the company
/// phone (null when not set) and the rental terms in each language (null when empty).
/// </summary>
public sealed record BookingTermsDto(
    ConfirmationMode ConfirmationMode,
    OnlinePaymentTiming OnlinePaymentTiming,
    OnlinePaymentAmount OnlinePaymentAmount,
    decimal AdvancePercent,
    string? CompanyPhone,
    string? RentalTermsAr,
    string? RentalTermsEn);

/// <summary>D66: whether delivery and collection are offered, and their fixed fees per trip (before tax).</summary>
public sealed record DeliveryOfferDto(bool Offered, decimal DeliveryFee, decimal CollectionFee);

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
    byte[] RowVersion,
    decimal OnlinePaymentDue = 0m,
    string? DeliveryAddress = null,
    string? CollectionAddress = null);

/// <summary>The time limits a date picker shows as disabled (D42): pickup lead time in minutes (0 for staff) and the minimum rental in hours.</summary>
public sealed record BookingTimeLimitsDto(int LeadTimeMinutes, int MinRentalHours);
