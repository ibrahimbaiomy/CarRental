using CarRental.Core.Common;
using CarRental.Core.Reports;
using CarRental.Core.Users;
using CarRental.Web.Infrastructure.Localization;
using CarRental.Web.Infrastructure.Reports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace CarRental.Web.Controllers;

/// <summary>
/// CSV download of a report (D5, D60): every row of the filters in the query string (<c>report</c>, <c>from</c>,
/// <c>to</c>; no ids, D48), not only the page on screen. The same role checks as the page run in
/// <see cref="ReportService"/>. Headers come in the page language (culture cookie).
/// </summary>
[ApiController]
[Authorize(Roles = AppRoles.StaffCsv)]
[Route("reports/export")]
public sealed class ReportExportController : ControllerBase
{
    private readonly ReportService _reports;
    private readonly IClock _clock;
    private readonly IStringLocalizer<SharedResource> _localizer;

    public ReportExportController(ReportService reports, IClock clock, IStringLocalizer<SharedResource> localizer)
    {
        _reports = reports;
        _clock = clock;
        _localizer = localizer;
    }

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Get([FromQuery] string? report, [FromQuery] string? from, [FromQuery] string? to)
    {
        if (ReportQuery.Kind(report) is not { } kind)
        {
            return NotFound();
        }

        var range = ReportQuery.Range(from, to, _clock.Today);
        var (result, csv) = kind switch
        {
            ReportKind.Bookings => Map(await _reports.BookingsAsync(range), ReportTables.Bookings),
            ReportKind.Revenue => Map(await _reports.RevenueAsync(range), ReportTables.Revenue),
            ReportKind.Payments => Map(await _reports.PaymentsAsync(range), ReportTables.Payments),
            ReportKind.Utilization => Map(await _reports.UtilizationAsync(range), ReportTables.Utilization),
            _ => Map(await _reports.IncidentsAsync(range), ReportTables.Incidents),
        };

        if (result.IsFailure)
        {
            return result.Errors[0].Code == CommonErrors.Forbidden
                ? Forbid()
                : Problem(statusCode: StatusCodes.Status400BadRequest, title: _localizer[$"Error.{result.Errors[0].Code}"]);
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        var name = $"{kind.ToString().ToLowerInvariant()}-{ReportQuery.Format(range.From)}-{ReportQuery.Format(range.To)}.csv";
        return File(csv!, "text/csv; charset=utf-8", name);
    }

    private (Result Result, byte[]? Csv) Map<TSummary, TRow>(Result<ReportDto<TSummary, TRow>> result, IReadOnlyList<ReportColumn<TRow>> columns) =>
        result.IsSuccess ? (result, ReportTables.Csv(columns, result.Value.Rows.Items, _clock, _localizer)) : (result, null);
}
