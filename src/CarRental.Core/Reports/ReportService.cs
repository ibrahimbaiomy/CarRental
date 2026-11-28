using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Handovers;
using CarRental.Core.Incidents;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Reports;

/// <summary>
/// Basic reports over company-local days (D52), read only. Who sees which report is decided here
/// (Instructions §5): bookings for every staff role; revenue and payments for Admin and Accountant;
/// utilization and incidents for Admin and Operations. Without a page every row is returned (CSV export).
/// </summary>
public class ReportService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public ReportService(IDbContextFactory<AppDbContext> contextFactory, ICurrentUser currentUser, IClock clock)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _clock = clock;
    }

    /// <summary>True when the current user may open the report.</summary>
    public bool CanView(ReportKind kind) => kind switch
    {
        ReportKind.Bookings => AnyRole(AppRoles.Admin, AppRoles.Operations, AppRoles.Accountant, AppRoles.Reception),
        ReportKind.Revenue or ReportKind.Payments => AnyRole(AppRoles.Admin, AppRoles.Accountant),
        ReportKind.Utilization or ReportKind.Incidents => AnyRole(AppRoles.Admin, AppRoles.Operations),
        _ => false,
    };

    /// <summary>The reports the current user may open, in display order.</summary>
    public IReadOnlyList<ReportKind> Available => Enum.GetValues<ReportKind>().Where(CanView).ToList();

    /// <summary>The range checks: both days, from not after to, at most <see cref="ReportRangeDto.MaxDays"/> days.</summary>
    public static Result<(DateOnly From, DateOnly To)> Validate(ReportRangeDto range)
    {
        ArgumentNullException.ThrowIfNull(range);
        if (range.From is not { } from || range.To is not { } to)
        {
            return Result<(DateOnly, DateOnly)>.Failure(ReportErrors.RangeRequired);
        }

        if (from > to)
        {
            return Result<(DateOnly, DateOnly)>.Failure(ReportErrors.RangeReversed);
        }

        if (to.DayNumber - from.DayNumber + 1 > ReportRangeDto.MaxDays)
        {
            return Result<(DateOnly, DateOnly)>.Failure(ReportErrors.RangeTooLong);
        }

        return (from, to);
    }

    /// <summary>Bookings whose pickup falls in the range, by pickup time.</summary>
    public Task<Result<ReportDto<BookingsSummaryDto, BookingReportRowDto>>> BookingsAsync(ReportRangeDto range, PageRequest? page = null) =>
        RunAsync(ReportKind.Bookings, range, async (db, start, end) =>
        {
            var query = db.Bookings.AsNoTracking().Where(b => b.PickupDate >= start && b.PickupDate < end);
            var stats = await query
                .Select(b => new { b.Status, b.Source, b.TotalAmount, Fee = b.CancellationFeeAmount, Tax = b.CancellationFeeTax })
                .ToListAsync();
            var summary = new BookingsSummaryDto(
                stats.Count,
                Enum.GetValues<BookingStatus>().Select(s => new CountDto<BookingStatus>(s, stats.Count(x => x.Status == s))).ToList(),
                Enum.GetValues<BookingSource>().Select(s => new CountDto<BookingSource>(s, stats.Count(x => x.Source == s))).ToList(),
                stats.Where(x => x.Status is BookingStatus.Pending or BookingStatus.Confirmed or BookingStatus.PickedUp or BookingStatus.Completed)
                    .Sum(x => x.TotalAmount),
                stats.Where(x => x.Status is BookingStatus.Cancelled or BookingStatus.NoShow).Sum(x => (x.Fee ?? 0m) + (x.Tax ?? 0m)));

            var rows = query.OrderBy(b => b.PickupDate).ThenBy(b => b.Id).Select(b => new BookingReportRowDto(
                b.Id,
                b.Number,
                b.Status,
                b.Source,
                b.Customer!.FullName,
                b.Car!.Make + " " + b.Car.Model + " " + b.Car.Year,
                b.Car.PlateNumber,
                b.PickupDate,
                b.ReturnDate,
                b.RentalDays,
                b.TotalAmount,
                b.Status == BookingStatus.Cancelled || b.Status == BookingStatus.NoShow
                    ? (b.CancellationFeeAmount ?? 0m) + (b.CancellationFeeTax ?? 0m)
                    : null));
            return (summary, await PageAsync(rows, stats.Count, page));
        });

    /// <summary>Non-void invoices issued in the range with what is paid on each (D39), and the daily series.</summary>
    public Task<Result<ReportDto<RevenueSummaryDto, RevenueReportRowDto>>> RevenueAsync(ReportRangeDto range, PageRequest? page = null) =>
        RunAsync(ReportKind.Revenue, range, async (db, start, end) =>
        {
            var query = db.Invoices.AsNoTracking().Where(i => i.Status != InvoiceStatus.Void && i.IssueDate >= start && i.IssueDate < end);
            var rows = query.OrderBy(i => i.IssueDate).ThenBy(i => i.Id).Select(i => new
            {
                i.Id,
                i.BookingId,
                i.Number,
                i.Type,
                i.Status,
                i.IssueDate,
                BookingNumber = i.Booking!.Number,
                i.CustomerName,
                i.Subtotal,
                Tax = i.TaxAmount,
                i.Total,
                Paid = RevenueSeries.Collected(db).Where(p => p.InvoiceId == i.Id)
                    .Sum(p => (decimal?)(p.Kind == PaymentKind.Refund ? -p.Amount : p.Amount)) ?? 0m,
            }).Select(i => new RevenueReportRowDto(
                i.Id, i.BookingId, i.Number, i.Type, i.Status, i.IssueDate, i.BookingNumber, i.CustomerName,
                i.Subtotal, i.Tax, i.Total, i.Paid, i.Total - i.Paid > 0m ? i.Total - i.Paid : 0m));

            var all = await rows.ToListAsync();
            var (from, to) = (RevenueSeries.LocalDay(_clock, start), RevenueSeries.LocalDay(_clock, end).AddDays(-1));
            var summary = new RevenueSummaryDto(
                all.Count,
                all.Sum(r => r.Subtotal),
                all.Sum(r => r.Tax),
                all.Sum(r => r.Total),
                all.Sum(r => r.Paid),
                all.Sum(r => r.Balance),
                all.Where(r => r.Type == InvoiceType.Rental).Sum(r => r.Total),
                all.Where(r => r.Type == InvoiceType.CancellationFee).Sum(r => r.Total),
                await RevenueSeries.DailyAsync(db, _clock, from, to));
            return (summary, Page(all, page));
        });

    /// <summary>Money that moved in the range: succeeded rows, plus flagged online payments already given back.</summary>
    public Task<Result<ReportDto<PaymentsSummaryDto, PaymentReportRowDto>>> PaymentsAsync(ReportRangeDto range, PageRequest? page = null) =>
        RunAsync(ReportKind.Payments, range, async (db, start, end) =>
        {
            var query = db.Payments.AsNoTracking()
                .Where(p => p.PaidAt >= start && p.PaidAt < end
                    && (p.Status == PaymentStatus.Succeeded || p.Status == PaymentStatus.Refunded));
            var all = await query.OrderBy(p => p.PaidAt).ThenBy(p => p.Id).Select(p => new PaymentReportRowDto(
                    p.Id,
                    p.BookingId,
                    p.PaidAt,
                    p.Booking!.Number,
                    p.Booking.Customer!.FullName,
                    p.Kind,
                    p.Method,
                    p.Status,
                    p.NeedsRefund,
                    p.Amount,
                    p.Invoice != null ? p.Invoice.Number : null))
                .ToListAsync();

            // Counted money: succeeded and never flagged (D45). A flagged payment given back has status Refunded.
            var counted = all.Where(p => p.Status == PaymentStatus.Succeeded && !p.NeedsRefund).ToList();
            decimal Sum(IEnumerable<PaymentReportRowDto> rows, PaymentKind kind) => rows.Where(p => p.Kind == kind).Sum(p => p.Amount);
            var byMethod = Enum.GetValues<PaymentMethod>().Select(m =>
            {
                var rows = counted.Where(p => p.Method == m).ToList();
                var (paid, applied, refunds) = (Sum(rows, PaymentKind.Payment), Sum(rows, PaymentKind.DepositApplied), Sum(rows, PaymentKind.Refund));
                return new PaymentMethodTotalsDto(m, paid, applied, refunds, paid + applied - refunds);
            }).ToList();
            var summary = new PaymentsSummaryDto(
                byMethod,
                byMethod.Sum(m => m.Net),
                Sum(counted, PaymentKind.Deposit),
                Sum(counted, PaymentKind.DepositApplied),
                Sum(counted, PaymentKind.DepositRefund),
                all.Where(p => p.NeedsRefund && p.Status == PaymentStatus.Succeeded).Sum(p => p.Amount),
                all.Where(p => p.Status == PaymentStatus.Refunded).Sum(p => p.Amount));
            return (summary, Page(all, page));
        });

    /// <summary>Rented and maintenance time per car over the measured part of the range (see <see cref="UtilizationSummaryDto"/>).</summary>
    public Task<Result<ReportDto<UtilizationSummaryDto, UtilizationReportRowDto>>> UtilizationAsync(ReportRangeDto range, PageRequest? page = null) =>
        RunAsync(ReportKind.Utilization, range, async (db, start, rangeEnd) =>
        {
            var now = _clock.UtcNow;
            var end = rangeEnd < now ? rangeEnd : now;
            var measured = end > start ? (end - start).TotalHours : 0d;

            var rentals = await (
                    from pickup in db.Handovers.AsNoTracking()
                    where pickup.Type == HandoverType.Pickup && pickup.HandledAt < end
                    let returned = db.Handovers.Where(r => r.BookingId == pickup.BookingId && r.Type == HandoverType.Return)
                        .Select(r => (DateTimeOffset?)r.HandledAt).FirstOrDefault()
                    where returned == null || returned > start
                    select new { pickup.Booking!.CarId, From = pickup.HandledAt, To = returned })
                .ToListAsync();
            var maintenance = await db.MaintenanceRecords.AsNoTracking()
                .Where(m => m.StartDate < end && (m.EndDate == null || m.EndDate > start))
                .Select(m => new { m.CarId, m.StartDate, m.EndDate })
                .ToListAsync();

            var rentedCars = rentals.Select(r => r.CarId).Distinct().ToList();
            var cars = await db.Cars.AsNoTracking()
                .Where(c => c.IsActive || rentedCars.Contains(c.Id))
                .Select(c => new { c.Id, Name = c.Make + " " + c.Model + " " + c.Year, c.PlateNumber, c.IsActive })
                .ToListAsync();

            double Hours(DateTimeOffset from, DateTimeOffset? to)
            {
                var a = from > start ? from : start;
                var b = to is { } t && t < end ? t : end;
                return b > a ? (b - a).TotalHours : 0d;
            }

            var all = cars.Select(c =>
                {
                    var mine = rentals.Where(r => r.CarId == c.Id).ToList();
                    var rented = mine.Sum(r => Hours(r.From, r.To));
                    var repair = maintenance.Where(m => m.CarId == c.Id).Sum(m => Hours(m.StartDate, m.EndDate));
                    return new UtilizationReportRowDto(c.Id, c.Name, c.PlateNumber, c.IsActive, mine.Count,
                        Math.Round(rented, 2), Math.Round(repair, 2), Percent(rented, measured));
                })
                .OrderByDescending(r => r.UtilizationPercent).ThenBy(r => r.CarName).ThenBy(r => r.PlateNumber)
                .ToList();

            var totalRented = all.Sum(r => r.RentedHours);
            var summary = new UtilizationSummaryDto(all.Count, Math.Round(measured, 2), Math.Round(totalRented, 2),
                Math.Round(all.Sum(r => r.MaintenanceHours), 2), Percent(totalRented, measured * all.Count));
            return (summary, Page(all, page));
        });

    /// <summary>Incidents that occurred in the range, newest last (D59).</summary>
    public Task<Result<ReportDto<IncidentsSummaryDto, IncidentReportRowDto>>> IncidentsAsync(ReportRangeDto range, PageRequest? page = null) =>
        RunAsync(ReportKind.Incidents, range, async (db, start, end) =>
        {
            var all = await db.Incidents.AsNoTracking()
                .Where(i => i.OccurredAt >= start && i.OccurredAt < end)
                .OrderBy(i => i.OccurredAt).ThenBy(i => i.Id)
                .Select(i => new IncidentReportRowDto(
                    i.Id,
                    i.Number,
                    i.OccurredAt,
                    i.Car!.Make + " " + i.Car.Model + " " + i.Car.Year,
                    i.Car.PlateNumber,
                    i.Severity,
                    i.Status,
                    i.Booking != null ? i.Booking.Number : null,
                    i.Location,
                    i.EstimatedCost))
                .ToListAsync();
            var summary = new IncidentsSummaryDto(
                all.Count,
                Enum.GetValues<IncidentSeverity>().Select(s => new CountDto<IncidentSeverity>(s, all.Count(i => i.Severity == s))).ToList(),
                Enum.GetValues<IncidentStatus>().Select(s => new CountDto<IncidentStatus>(s, all.Count(i => i.Status == s))).ToList(),
                all.Sum(i => i.EstimatedCost ?? 0m),
                all.GroupBy(i => (i.CarName, i.PlateNumber))
                    .Select(g => new IncidentCarCountDto(g.Key.CarName, g.Key.PlateNumber, g.Count(), g.Sum(i => i.EstimatedCost ?? 0m)))
                    .OrderByDescending(c => c.Count).ThenBy(c => c.CarName).ThenBy(c => c.PlateNumber)
                    .ToList());
            return (summary, Page(all, page));
        });

    private bool AnyRole(params string[] roles) => roles.Any(_currentUser.IsInRole);

    private async Task<Result<ReportDto<TSummary, TRow>>> RunAsync<TSummary, TRow>(
        ReportKind kind,
        ReportRangeDto range,
        Func<AppDbContext, DateTimeOffset, DateTimeOffset, Task<(TSummary Summary, PagedResult<TRow> Rows)>> build)
    {
        if (!CanView(kind))
        {
            return Result<ReportDto<TSummary, TRow>>.Failure(CommonErrors.Forbidden);
        }

        var valid = Validate(range);
        if (valid.IsFailure)
        {
            return Result<ReportDto<TSummary, TRow>>.FromFailure(valid);
        }

        var (from, to) = valid.Value;
        await using var db = await _contextFactory.CreateDbContextAsync();
        var (summary, rows) = await build(db, _clock.GetUtcRange(from).StartUtc, _clock.GetUtcRange(to).EndUtc);
        return new ReportDto<TSummary, TRow>(from, to, summary, rows);
    }

    private static async Task<PagedResult<T>> PageAsync<T>(IQueryable<T> rows, int total, PageRequest? page)
    {
        if (page is null)
        {
            var all = await rows.ToListAsync();
            return new PagedResult<T>(all, all.Count, 1, Math.Max(1, all.Count));
        }

        var items = await rows.Skip(page.Skip).Take(page.SafePageSize).ToListAsync();
        return new PagedResult<T>(items, total, page.SafePage, page.SafePageSize);
    }

    private static PagedResult<T> Page<T>(IReadOnlyList<T> all, PageRequest? page) => page is null
        ? new PagedResult<T>(all, all.Count, 1, Math.Max(1, all.Count))
        : new PagedResult<T>(all.Skip(page.Skip).Take(page.SafePageSize).ToList(), all.Count, page.SafePage, page.SafePageSize);

    private static decimal Percent(double part, double whole) => whole <= 0 ? 0m : Math.Round((decimal)(part / whole * 100), 1);
}
