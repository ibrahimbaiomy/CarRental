using System.Globalization;
using CarRental.Core.Settings;
using Microsoft.Extensions.Localization;

namespace CarRental.Web.Infrastructure.Bookings;

/// <summary>Localized booking sentences shared by the staff and renter screens.</summary>
public static class BookingText
{
    /// <summary>The cancellation policy in one sentence (D24): free window, fee, and whether tax is added.</summary>
    public static string Policy(this IStringLocalizer localizer, CancellationFeeMode mode, decimal value, int freeHours, bool taxable)
    {
        var fee = mode == CancellationFeeMode.Percent
            ? value.ToString("0.##", CultureInfo.CurrentCulture) + "%"
            : value.ToString("N2", CultureInfo.CurrentCulture) + " " + localizer["Currency_EGP"];
        var text = string.Format(CultureInfo.CurrentCulture, localizer["Bookings_PolicyText"], freeHours, fee);
        return taxable ? $"{text} {localizer["Bookings_PolicyTaxable"]}" : text;
    }
}
