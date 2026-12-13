using System.Globalization;
using CarRental.Core.Settings;
using CarRental.Web.Components.Shared;
using CarRental.Web.Infrastructure.Localization;
using Microsoft.Extensions.Localization;

namespace CarRental.Web.Infrastructure.Bookings;

/// <summary>
/// The rental terms of the booking page (D67) in the current UI language, one sentence per term, from
/// <see cref="RentalTermsDto"/>: minimum duration, late return, age and licence (with the driver when the service is
/// on), deposit, driver service, delivery and collection, and one "before tax" note for the fees. Parts the settings
/// turn off are left out.
/// </summary>
public static class RentalTermsText
{
    public static IReadOnlyList<string> Lines(IStringLocalizer L, RentalTermsDto t)
    {
        var lines = new List<string>
        {
            t.MinRentalHours % 24 != 0 ? Format(L["Terms_MinRentalHours"], t.MinRentalHours)
            : t.MinRentalHours == 24 ? L["Terms_MinRentalOneDay"]
            : Format(L["Terms_MinRentalDays"], t.MinRentalHours / 24),
        };

        if (t.LateReturn is { } late)
        {
            lines.Add(late.GraceMinutes > 0
                ? Format(L["Terms_LateReturnGrace"], late.GraceMinutes, Amount(L, late.FeePerHour))
                : Format(L["Terms_LateReturn"], Amount(L, late.FeePerHour)));
        }

        var licence = Format(L["Terms_Licence"], t.MinRenterAge);
        lines.Add(t.DriverWhenLicenseFails ? $"{licence} {L["Terms_LicenceDriver"]}" : licence);

        if (t.DepositAmount > 0)
        {
            lines.Add(Format(L["Terms_Deposit"], Amount(L, t.DepositAmount)));
        }

        if (t.DriverDailyFee is { } driverFee)
        {
            lines.Add(driverFee > 0 ? Format(L["Terms_Driver"], Amount(L, driverFee)) : L["Terms_DriverFree"]);
        }

        if (t.Delivery is { } delivery)
        {
            lines.Add(Format(L["Terms_Delivery"], Fee(L, delivery.DeliveryFee), Fee(L, delivery.CollectionFee)));
        }

        // One note for the fees above (D39); the deposit is held money and never taxed (D40).
        var anyFee = t.LateReturn is not null || t.DriverDailyFee > 0
            || t.Delivery is not null && (t.Delivery.DeliveryFee > 0 || t.Delivery.CollectionFee > 0);
        if (t.TaxPercent > 0 && anyFee)
        {
            lines.Add(Format(L["Terms_FeesBeforeTax"], t.TaxPercent.ToString("0.##", CultureInfo.CurrentCulture)));
        }

        return lines;
    }

    /// <summary>The additional terms in the current language, the other language when that is empty, null when both are.</summary>
    public static string? Additional(RentalTermsDto t) =>
        AppCultures.CurrentLanguage == "en" ? t.AdditionalTermsEn ?? t.AdditionalTermsAr : t.AdditionalTermsAr ?? t.AdditionalTermsEn;

    /// <summary>A delivery or collection fee: the amount, or "free".</summary>
    private static string Fee(IStringLocalizer L, decimal value) => value > 0 ? Amount(L, value) : L["Terms_Free"];

    /// <summary>A money amount like the Money component (figures, then the currency), kept on one line.</summary>
    private static string Amount(IStringLocalizer L, decimal value) =>
        MoneyFormat.Number(value, compact: true) + " " + L["Currency_EGP"];

    private static string Format(string format, params object[] args) => string.Format(CultureInfo.CurrentCulture, format, args);
}
