using System.Globalization;

namespace CarRental.Web.Infrastructure.Bookings;

/// <summary>
/// Company-local wall-clock times in query strings and form fields (D64, D67, D52): the
/// <c>datetime-local</c> input format "yyyy-MM-ddTHH:mm", culture-independent.
/// </summary>
public static class LocalTimeParam
{
    public const string Format = "yyyy-MM-ddTHH:mm";

    public static string ToParam(DateTime local) => local.ToString(Format, CultureInfo.InvariantCulture);

    public static DateTime? Parse(string? value) =>
        DateTime.TryParseExact(value?.Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
            ? local
            : null;
}
