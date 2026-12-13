namespace CarRental.Core.Settings;

/// <summary>Late return (D25): the grace minutes and the fee per hour, capped at one day's rent for each started day late.</summary>
public sealed record LateReturnTermDto(int GraceMinutes, decimal FeePerHour);

/// <summary>Delivery and collection (D66): fixed fees per trip.</summary>
public sealed record DeliveryTermDto(decimal DeliveryFee, decimal CollectionFee);

/// <summary>
/// The rental terms shown on the booking page (D67), built from the current settings and the car's category deposit, so
/// they always match what will apply. The page writes them in the viewer's language. A null part is not shown:
/// <see cref="LateReturn"/> without a late fee, <see cref="DriverDailyFee"/> and <see cref="Delivery"/> with the service
/// off. <see cref="DepositAmount"/> 0 means no deposit term. <see cref="DriverWhenLicenseFails"/>: the driver service is
/// on, so a renter whose licence or age fails D16 gets a driver (D26). Fees are before tax when
/// <see cref="TaxPercent"/> is above 0. The additional terms are the staff's free text, null when empty.
/// </summary>
public sealed record RentalTermsDto(
    int MinRentalHours,
    LateReturnTermDto? LateReturn,
    int MinRenterAge,
    bool DriverWhenLicenseFails,
    decimal DepositAmount,
    decimal? DriverDailyFee,
    DeliveryTermDto? Delivery,
    decimal TaxPercent,
    string? AdditionalTermsAr,
    string? AdditionalTermsEn);

public static class RentalTerms
{
    public static RentalTermsDto For(RentalSettings settings, decimal depositAmount) => new(
        settings.MinRentalHours,
        settings.LateFeePerHour > 0 ? new LateReturnTermDto(settings.GraceMinutes, settings.LateFeePerHour) : null,
        settings.MinRenterAge,
        settings.DriverEnabled,
        depositAmount > 0 ? depositAmount : 0,
        settings.DriverEnabled ? settings.DriverDailyFee : null,
        settings.DeliveryEnabled ? new DeliveryTermDto(settings.DeliveryFee, settings.CollectionFee) : null,
        settings.TaxPercent,
        string.IsNullOrWhiteSpace(settings.AdditionalTermsAr) ? null : settings.AdditionalTermsAr,
        string.IsNullOrWhiteSpace(settings.AdditionalTermsEn) ? null : settings.AdditionalTermsEn);
}
