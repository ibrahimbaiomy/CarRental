using CarRental.Core.Bookings;
using CarRental.Core.Fleet;
using CarRental.Core.Maintenance;

namespace CarRental.Core.Reports;

/// <summary>
/// The staff dashboard for the current user's role (Instructions §5). A section the role does not see is
/// null (lists) or false (flags). Times are UTC; screens show them through IClock (D52). "Today" is the
/// company-local day.
/// </summary>
public sealed class DashboardDto
{
    public DateOnly Today { get; init; }

    /// <summary>Today's pickups and returns, fleet status, overdue rentals, Pending requests (Admin, Operations, Reception).</summary>
    public bool ShowsOperations { get; init; }

    /// <summary>Revenue snapshot and the daily chart (Admin, Accountant).</summary>
    public bool ShowsMoney { get; init; }

    /// <summary>Confirmed bookings with pickup today that still hold the car.</summary>
    public IReadOnlyList<DashboardBookingDto>? PickupsToday { get; init; }

    /// <summary>PickedUp bookings due back today.</summary>
    public IReadOnlyList<DashboardBookingDto>? ReturnsToday { get; init; }

    /// <summary>Active cars by displayed status (D32), every status present (0 when none).</summary>
    public IReadOnlyList<FleetStatusCountDto>? Fleet { get; init; }

    /// <summary>PickedUp bookings past their return plus the saved grace (D25), with the next booking of the car (D31).</summary>
    public IReadOnlyList<OverdueRentalDto>? Overdue { get; init; }

    /// <summary>Pending bookings whose required payment is in, waiting for staff (D50).</summary>
    public IReadOnlyList<PendingRequestDto>? PaidPending { get; init; }

    /// <summary>Unpaid Pending requests with no payment awaited, waiting longer than <see cref="DashboardRules.OldPendingHours"/> (D31, D44).</summary>
    public IReadOnlyList<PendingRequestDto>? OldPending { get; init; }

    /// <summary>Online money flagged NeedsRefund, not yet given back (D45). Admin, Operations, Accountant.</summary>
    public IReadOnlyList<NeedsRefundDto>? NeedsRefund { get; init; }

    /// <summary>Held Pending/Confirmed bookings that a maintenance record overlaps, turnaround included (D31). Admin, Operations.</summary>
    public IReadOnlyList<MaintenanceOverlapDto>? MaintenanceOverlaps { get; init; }

    /// <summary>Outbox rows marked Failed (D33). Admin only.</summary>
    public int? FailedNotifications { get; init; }

    public RevenueSnapshotDto? Revenue { get; init; }
}

public sealed record DashboardBookingDto(
    int Id,
    string Number,
    BookingStatus Status,
    string CustomerName,
    string CustomerPhone,
    string CarName,
    string PlateNumber,
    DateTimeOffset PickupDate,
    DateTimeOffset ReturnDate);

public sealed record FleetStatusCountDto(CarStatus Status, int Count);

/// <summary>
/// An overdue rental. <see cref="NextBooking"/> is the car's next held booking (Pending not lapsed, or
/// Confirmed); <see cref="AtRisk"/> when its pickup minus the turnaround is within
/// <see cref="DashboardRules.AtRiskHours"/> from now.
/// </summary>
public sealed record OverdueRentalDto(DashboardBookingDto Booking, DashboardBookingDto? NextBooking, bool AtRisk);

/// <summary>A Pending request. <see cref="IsOld"/>: created more than <see cref="DashboardRules.OldPendingHours"/> ago.</summary>
public sealed record PendingRequestDto(DashboardBookingDto Booking, DateTimeOffset CreatedAt, decimal Paid, bool IsOld);

public sealed record NeedsRefundDto(int BookingId, string BookingNumber, string CustomerName, decimal Amount, DateTimeOffset PaidAt);

public sealed record MaintenanceOverlapDto(
    DashboardBookingDto Booking,
    MaintenanceType MaintenanceType,
    DateTimeOffset MaintenanceStart,
    DateTimeOffset? MaintenanceEnd);

/// <summary>
/// Money on the dashboard. Invoiced: totals of non-void invoices by company-local issue day (D39, never the
/// deposit, D40). Collected: money paid toward invoices (Payment + DepositApplied − Refund, succeeded,
/// never NeedsRefund money, D45) by company-local day.
/// </summary>
public sealed record RevenueSnapshotDto(
    RevenueDayDto Today,
    decimal MonthInvoiced,
    decimal MonthCollected,
    IReadOnlyList<RevenueDayDto> Last30Days);

public sealed record RevenueDayDto(DateOnly Day, decimal Invoiced, decimal Collected);
