using System.Globalization;
using System.Text;
using CarRental.Core.Common;
using CarRental.Core.Reports;
using Microsoft.Extensions.Localization;

namespace CarRental.Web.Infrastructure.Reports;

/// <summary>A report column: resource key of its header and the row value (text, number, enum, local date-time).</summary>
public sealed record ReportColumn<TRow>(string HeaderKey, Func<TRow, object?> Value);

/// <summary>
/// The columns of each report, shared by the reports page and the CSV export so both show the same data.
/// Enums are shown through their resource labels (<c>{Enum}_{Value}</c>), date-times in company-local time (D52).
/// </summary>
public static class ReportTables
{
    /// <summary>The plate column: shown as one unbroken left-to-right run on the page (UI guidelines §1.4).</summary>
    public const string PlateColumn = "Reports_Col_Plate";

    public static readonly IReadOnlyList<ReportColumn<BookingReportRowDto>> Bookings =
    [
        new("Reports_Col_Booking", r => r.Number),
        new("Reports_Col_Status", r => r.Status),
        new("Reports_Col_Source", r => r.Source),
        new("Reports_Col_Customer", r => r.CustomerName),
        new("Reports_Col_Car", r => r.CarName),
        new("Reports_Col_Plate", r => r.PlateNumber),
        new("Reports_Col_Pickup", r => r.PickupDate),
        new("Reports_Col_Return", r => r.ReturnDate),
        new("Reports_Col_Days", r => r.RentalDays),
        new("Reports_Col_Total", r => r.TotalAmount),
        new("Reports_Col_CancellationFee", r => r.CancellationFee),
    ];

    public static readonly IReadOnlyList<ReportColumn<RevenueReportRowDto>> Revenue =
    [
        new("Reports_Col_Invoice", r => r.Number),
        new("Reports_Col_Type", r => r.Type),
        new("Reports_Col_Status", r => r.Status),
        new("Reports_Col_IssueDate", r => r.IssueDate),
        new("Reports_Col_Booking", r => r.BookingNumber),
        new("Reports_Col_Customer", r => r.CustomerName),
        new("Reports_Col_Subtotal", r => r.Subtotal),
        new("Reports_Col_Tax", r => r.Tax),
        new("Reports_Col_Total", r => r.Total),
        new("Reports_Col_Paid", r => r.Paid),
        new("Reports_Col_Balance", r => r.Balance),
    ];

    public static readonly IReadOnlyList<ReportColumn<PaymentReportRowDto>> Payments =
    [
        new("Reports_Col_PaidAt", r => r.PaidAt),
        new("Reports_Col_Booking", r => r.BookingNumber),
        new("Reports_Col_Customer", r => r.CustomerName),
        new("Reports_Col_Kind", r => r.Kind),
        new("Reports_Col_Method", r => r.Method),
        new("Reports_Col_Status", r => r.Status),
        new("Reports_Col_NeedsRefund", r => r.NeedsRefund),
        new("Reports_Col_Amount", r => r.Amount),
        new("Reports_Col_Invoice", r => r.InvoiceNumber),
    ];

    public static readonly IReadOnlyList<ReportColumn<UtilizationReportRowDto>> Utilization =
    [
        new("Reports_Col_Car", r => r.CarName),
        new("Reports_Col_Plate", r => r.PlateNumber),
        new("Reports_Col_Active", r => r.IsActive),
        new("Reports_Col_Rentals", r => r.Rentals),
        new("Reports_Col_RentedHours", r => r.RentedHours),
        new("Reports_Col_MaintenanceHours", r => r.MaintenanceHours),
        new("Reports_Col_Utilization", r => r.UtilizationPercent),
    ];

    public static readonly IReadOnlyList<ReportColumn<IncidentReportRowDto>> Incidents =
    [
        new("Reports_Col_Incident", r => r.Number),
        new("Reports_Col_OccurredAt", r => r.OccurredAt),
        new("Reports_Col_Car", r => r.CarName),
        new("Reports_Col_Plate", r => r.PlateNumber),
        new("Reports_Col_Severity", r => r.Severity),
        new("Reports_Col_Status", r => r.Status),
        new("Reports_Col_Booking", r => r.BookingNumber),
        new("Reports_Col_Location", r => r.Location),
        new("Reports_Col_EstimatedCost", r => r.EstimatedCost),
    ];

    /// <summary>True for values shown aligned to the end (numbers).</summary>
    public static bool IsNumber(object? value) => value is decimal or int or double;

    /// <summary>Text for the page, in the current culture (Western digits in both languages, D21).</summary>
    public static string Display(object? value, IClock clock, IStringLocalizer localizer) => value switch
    {
        null => string.Empty,
        decimal d => d.ToString("N2", CultureInfo.CurrentCulture),
        double h => h.ToString("N2", CultureInfo.CurrentCulture),
        int i => i.ToString(CultureInfo.CurrentCulture),
        bool b => localizer[b ? "Common_Yes" : "Common_No"],
        DateTimeOffset t => clock.ToLocal(t).ToString("g", CultureInfo.CurrentCulture),
        Enum e => localizer[$"{e.GetType().Name}_{e}"],
        _ => value.ToString() ?? string.Empty,
    };

    /// <summary>
    /// A CSV file of the rows: UTF-8 with a byte order mark (so Excel reads Arabic), headers in the page language,
    /// numbers with a decimal point and no grouping, dates as company-local <c>yyyy-MM-dd HH:mm</c>.
    /// </summary>
    public static byte[] Csv<TRow>(IReadOnlyList<ReportColumn<TRow>> columns, IEnumerable<TRow> rows, IClock clock, IStringLocalizer localizer)
    {
        var csv = new StringBuilder();
        csv.AppendJoin(',', columns.Select(c => Quote(localizer[c.HeaderKey]))).Append("\r\n");
        foreach (var row in rows)
        {
            csv.AppendJoin(',', columns.Select(c => CsvCell(c.Value(row), clock, localizer))).Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    private static string CsvCell(object? value, IClock clock, IStringLocalizer localizer) => value switch
    {
        null => string.Empty,
        decimal d => d.ToString("0.00", CultureInfo.InvariantCulture),
        double h => h.ToString("0.##", CultureInfo.InvariantCulture),
        int i => i.ToString(CultureInfo.InvariantCulture),
        DateTimeOffset t => clock.ToLocal(t).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        _ => Quote(Display(value, clock, localizer)),
    };

    /// <summary>
    /// Quotes a text cell. Text that a spreadsheet would run as a formula (starting with =, +, -, @, tab or
    /// carriage return; names and notes are typed by users) gets a leading apostrophe.
    /// </summary>
    private static string Quote(string text)
    {
        if (text.Length > 0 && "=+-@\t\r".Contains(text[0], StringComparison.Ordinal))
        {
            text = "'" + text;
        }

        return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}

/// <summary>The reports page and the export read the same query string: <c>report</c>, <c>from</c>, <c>to</c> (no ids, D48).</summary>
public static class ReportQuery
{
    public const string DateFormat = "yyyy-MM-dd";

    /// <summary>The report by name (any case); null when unknown or missing.</summary>
    public static ReportKind? Kind(string? name) =>
        Enum.TryParse<ReportKind>(name, ignoreCase: true, out var kind) && Enum.IsDefined(kind) && !int.TryParse(name, out _) ? kind : null;

    /// <summary>The days of the query; both missing gives the current month, an unreadable day counts as missing.</summary>
    public static ReportRangeDto Range(string? from, string? to, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(from) && string.IsNullOrWhiteSpace(to))
        {
            return ReportRangeDto.CurrentMonth(today);
        }

        return new ReportRangeDto(Day(from), Day(to));
    }

    public static string Format(DateOnly? day) => day?.ToString(DateFormat, CultureInfo.InvariantCulture) ?? string.Empty;

    /// <param name="size">Rows per page when not the DefaultPageSize setting (D69).</param>
    public static string Url(string basePath, ReportKind kind, DateOnly? from, DateOnly? to, int page = 1, int? size = null) =>
        $"{basePath}?report={kind.ToString().ToLowerInvariant()}&from={Format(from)}&to={Format(to)}"
        + (page > 1 ? $"&page={page}" : string.Empty)
        + (size is { } s ? $"&size={s}" : string.Empty);

    private static DateOnly? Day(string? value) =>
        DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}
