using System.Globalization;
using CarRental.Core.Customers;

namespace CarRental.Core.Common;

/// <summary>
/// The two display cultures (D21), used by pages, invoices and emails alike. Arabic is <c>ar-EG</c> (Gregorian
/// calendar, Arabic month and day names) with Western digits and Western number punctuation: <c>1,234.50</c>,
/// <c>-5</c>, <c>14%</c>, and dates without hidden direction marks, so booking numbers, amounts, phones and dates
/// look the same in an email and on the site, in both languages.
/// </summary>
public static class DisplayCultures
{
    public const string ArabicName = "ar-EG";
    public const string EnglishName = "en-US";

    private static readonly string[] WesternDigits = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9"];

    /// <summary>Invisible direction marks some Arabic patterns carry (RLM, LRM, ALM).</summary>
    private static readonly char[] DirectionMarks = ['‏', '‎', '؜'];

    public static CultureInfo Arabic { get; } = BuildArabic();

    public static CultureInfo English { get; } = CultureInfo.ReadOnly(new CultureInfo(EnglishName));

    /// <summary>"ar" or "en" (Customer.PreferredLanguage) to its display culture; anything else is Arabic.</summary>
    public static CultureInfo For(string? language) => language == Languages.English ? English : Arabic;

    private static CultureInfo BuildArabic()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo(ArabicName).Clone();

        var number = culture.NumberFormat;
        number.NativeDigits = WesternDigits;
        number.DigitSubstitution = DigitShapes.None;
        number.NumberDecimalSeparator = ".";
        number.NumberGroupSeparator = ",";
        number.CurrencyDecimalSeparator = ".";
        number.CurrencyGroupSeparator = ",";
        number.PercentDecimalSeparator = ".";
        number.PercentGroupSeparator = ",";
        number.PercentSymbol = "%";
        number.PerMilleSymbol = "‰";
        number.NegativeSign = "-";
        number.PositiveSign = "+";

        var dates = culture.DateTimeFormat;
        dates.ShortDatePattern = Clean(dates.ShortDatePattern);
        dates.LongDatePattern = Clean(dates.LongDatePattern);
        dates.ShortTimePattern = Clean(dates.ShortTimePattern);
        dates.LongTimePattern = Clean(dates.LongTimePattern);
        dates.FullDateTimePattern = Clean(dates.FullDateTimePattern);
        dates.MonthDayPattern = Clean(dates.MonthDayPattern);
        dates.YearMonthPattern = Clean(dates.YearMonthPattern);
        dates.DateSeparator = Clean(dates.DateSeparator);
        dates.TimeSeparator = Clean(dates.TimeSeparator);

        return CultureInfo.ReadOnly(culture);
    }

    private static string Clean(string pattern) => string.Concat(pattern.Where(c => !DirectionMarks.Contains(c)));
}
