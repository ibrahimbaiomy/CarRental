using System.Globalization;

namespace CarRental.Web.Components.Shared;

/// <summary>
/// The figures of an EGP amount (D10). Display prices (the home hero, car cards, the /book header) drop ".00" when
/// the amount is whole: 4,000. Invoices, the price summary and staff screens keep two decimals: 4,000.00.
/// </summary>
public static class MoneyFormat
{
    public static string Number(decimal value, bool compact, IFormatProvider? culture = null) =>
        value.ToString(compact && value == decimal.Truncate(value) ? "N0" : "N2", culture ?? CultureInfo.CurrentCulture);
}
