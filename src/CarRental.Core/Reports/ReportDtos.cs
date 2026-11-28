using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Incidents;

namespace CarRental.Core.Reports;

/// <summary>The five reports (Instructions §5). Used in the query string by name (no ids, D48).</summary>
public enum ReportKind
{
    Bookings,
    Revenue,
    Payments,
    Utilization,
    Incidents,
}

/// <summary>Error codes of the reports (localized as <c>Error.{Code}</c>).</summary>
public static class ReportErrors
{
    public const string RangeRequired = "Reports.RangeRequired";
    public const string RangeReversed = "Reports.RangeReversed";
    public const string RangeTooLong = "Reports.RangeTooLong";
}

/// <summary>Company-local days, both included (D52); at most <see cref="MaxDays"/> days.</summary>
public sealed record ReportRangeDto(DateOnly? From, DateOnly? To)
{
    public const int MaxDays = 366;

    /// <summary>The default range: the current month up to its last day.</summary>
    public static ReportRangeDto CurrentMonth(DateOnly today)
    {
        var first = new DateOnly(today.Year, today.Month, 1);
        return new ReportRangeDto(first, first.AddMonths(1).AddDays(-1));
    }
}

/// <summary>A report: its summary and its rows (one page, or every row for the CSV export when no page is asked).</summary>
public sealed record ReportDto<TSummary, TRow>(DateOnly From, DateOnly To, TSummary Summary, PagedResult<TRow> Rows);

// ---- bookings: bookings whose pickup falls in the range ----

public sealed record CountDto<TKey>(TKey Key, int Count);

/// <summary>
/// Booked value: totals of the bookings that went ahead or still hold the car (Pending, Confirmed, PickedUp,
/// Completed; the booking's stored total, D11). Cancellation fees: fee plus tax of Cancelled and NoShow
/// bookings, as stored at cancellation (D24).
/// </summary>
public sealed record BookingsSummaryDto(
    int Count,
    IReadOnlyList<CountDto<BookingStatus>> ByStatus,
    IReadOnlyList<CountDto<BookingSource>> BySource,
    decimal BookedValue,
    decimal CancellationFees);

public sealed record BookingReportRowDto(
    int Id,
    string Number,
    BookingStatus Status,
    BookingSource Source,
    string CustomerName,
    string CarName,
    string PlateNumber,
    DateTimeOffset PickupDate,
    DateTimeOffset ReturnDate,
    int RentalDays,
    decimal TotalAmount,
    decimal? CancellationFee);

// ---- revenue: non-void invoices by issue day ----

/// <summary>
/// Non-void invoices issued in the range (D39), never the deposit (D40). A rental invoice stays open until the
/// booking is Completed, so its total can still grow (extension, late fee, extra charges).
/// </summary>
public sealed record RevenueSummaryDto(
    int Count,
    decimal Subtotal,
    decimal Tax,
    decimal Total,
    decimal Paid,
    decimal Balance,
    decimal RentalTotal,
    decimal CancellationFeeTotal,
    IReadOnlyList<RevenueDayDto> Daily);

public sealed record RevenueReportRowDto(
    int Id,
    int BookingId,
    string Number,
    InvoiceType Type,
    InvoiceStatus Status,
    DateTimeOffset IssueDate,
    string BookingNumber,
    string CustomerName,
    decimal Subtotal,
    decimal Tax,
    decimal Total,
    decimal Paid,
    decimal Balance);

// ---- payments: money that moved in the range ----

/// <summary>Per method: Payment, DepositApplied and Refund rows; Net = Payment + DepositApplied − Refund.</summary>
public sealed record PaymentMethodTotalsDto(PaymentMethod Method, decimal Payments, decimal DepositApplied, decimal Refunds, decimal Net);

/// <summary>
/// Collected money by method (the dashboard's "collected", D39); the deposit as held money (collected,
/// applied to invoices, returned, D40); online money flagged NeedsRefund, listed and never counted (D45).
/// </summary>
public sealed record PaymentsSummaryDto(
    IReadOnlyList<PaymentMethodTotalsDto> ByMethod,
    decimal NetCollected,
    decimal DepositCollected,
    decimal DepositApplied,
    decimal DepositReturned,
    decimal NeedsRefundReceived,
    decimal NeedsRefundGivenBack);

/// <summary>A succeeded payment row, or a flagged online payment already given back (status Refunded).</summary>
public sealed record PaymentReportRowDto(
    int Id,
    int BookingId,
    DateTimeOffset PaidAt,
    string BookingNumber,
    string CustomerName,
    PaymentKind Kind,
    PaymentMethod Method,
    PaymentStatus Status,
    bool NeedsRefund,
    decimal Amount,
    string? InvoiceNumber);

// ---- car utilization ----

/// <summary>
/// Time measured from the range start to the earlier of its end and now (no future time). Rented: from the
/// pickup handover to the return handover, or until now while the car is out (D56). Maintenance: from start to
/// end, an open record until now (D31). Utilization = rented hours / measured hours.
/// </summary>
public sealed record UtilizationSummaryDto(int Cars, double MeasuredHours, double RentedHours, double MaintenanceHours, decimal UtilizationPercent);

public sealed record UtilizationReportRowDto(
    int CarId,
    string CarName,
    string PlateNumber,
    bool IsActive,
    int Rentals,
    double RentedHours,
    double MaintenanceHours,
    decimal UtilizationPercent);

// ---- incidents: by occurred time ----

public sealed record IncidentCarCountDto(string CarName, string PlateNumber, int Count, decimal EstimatedCost);

/// <summary>Estimated costs are information only, never invoiced (D59).</summary>
public sealed record IncidentsSummaryDto(
    int Count,
    IReadOnlyList<CountDto<IncidentSeverity>> BySeverity,
    IReadOnlyList<CountDto<IncidentStatus>> ByStatus,
    decimal EstimatedCost,
    IReadOnlyList<IncidentCarCountDto> ByCar);

public sealed record IncidentReportRowDto(
    int Id,
    string Number,
    DateTimeOffset OccurredAt,
    string CarName,
    string PlateNumber,
    IncidentSeverity Severity,
    IncidentStatus Status,
    string? BookingNumber,
    string? Location,
    decimal? EstimatedCost);
