using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Handovers;
using CarRental.Core.Incidents;
using CarRental.Core.Reports;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Reports;

// The five reports (Instructions §5): range rules, roles, totals and what is never counted (deposit, NeedsRefund).
// One database for the class; each test uses its own days, so its totals are exact.
public class ReportTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public ReportTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff(AppRoles.Admin);
    }

    private DateOnly Today => _data.Clock.Today;

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    private DateTimeOffset DayStart(DateOnly day) => _data.Clock.GetUtcRange(day).StartUtc;

    private DateTimeOffset DayEnd(DateOnly day) => _data.Clock.GetUtcRange(day).EndUtc;

    [Fact]
    public async Task The_range_needs_both_days_in_order_and_at_most_366_days()
    {
        var reports = Service();
        Assert.Contains((await reports.BookingsAsync(new(null, Today))).Errors, e => e.Code == ReportErrors.RangeRequired);
        Assert.Contains((await reports.BookingsAsync(new(Today, null))).Errors, e => e.Code == ReportErrors.RangeRequired);
        Assert.Contains((await reports.BookingsAsync(new(Today, Today.AddDays(-1)))).Errors, e => e.Code == ReportErrors.RangeReversed);
        Assert.Contains((await reports.BookingsAsync(new(Today, Today.AddDays(366)))).Errors, e => e.Code == ReportErrors.RangeTooLong);
        Assert.True((await reports.BookingsAsync(new(Today, Today.AddDays(365)))).IsSuccess);
        Assert.True((await reports.BookingsAsync(new(Today, Today))).IsSuccess);

        var month = ReportRangeDto.CurrentMonth(new DateOnly(2028, 2, 10));
        Assert.Equal(new ReportRangeDto(new DateOnly(2028, 2, 1), new DateOnly(2028, 2, 29)), month);
    }

    [Theory]
    [InlineData(AppRoles.Admin, true, true, true)]
    [InlineData(AppRoles.Operations, true, false, true)]
    [InlineData(AppRoles.Accountant, true, true, false)]
    [InlineData(AppRoles.Reception, true, false, false)]
    [InlineData(AppRoles.Customer, false, false, false)]
    public async Task Each_role_opens_its_reports(string role, bool bookings, bool money, bool operations)
    {
        _core.CurrentUser.SetRoles(role);
        var reports = Service();
        var range = new ReportRangeDto(Today, Today);

        Assert.Equal(bookings, (await reports.BookingsAsync(range)).IsSuccess);
        Assert.Equal(money, (await reports.RevenueAsync(range)).IsSuccess);
        Assert.Equal(money, (await reports.PaymentsAsync(range)).IsSuccess);
        Assert.Equal(operations, (await reports.UtilizationAsync(range)).IsSuccess);
        Assert.Equal(operations, (await reports.IncidentsAsync(range)).IsSuccess);
        if (!money)
        {
            Assert.Contains((await reports.RevenueAsync(range)).Errors, e => e.Code == CommonErrors.Forbidden);
        }

        Assert.Equal(
            new[] { (ReportKind.Bookings, bookings), (ReportKind.Revenue, money), (ReportKind.Payments, money), (ReportKind.Utilization, operations), (ReportKind.Incidents, operations) }
                .Where(x => x.Item2).Select(x => x.Item1),
            reports.Available);
    }

    [Fact]
    public async Task Bookings_report_counts_pickups_of_the_local_days_with_value_and_fees()
    {
        var day = Today.AddDays(200);
        var customer = await _data.CustomerAsync();
        var car = await _data.CarAsync();
        async Task<int> Book(DateTimeOffset pickup, BookingStatus status, BookingSource source = BookingSource.Staff, decimal total = 1000m,
            decimal? fee = null, decimal? tax = null) =>
            await _data.RawBookingAsync(car, customer, pickup, pickup.AddDays(1), status, change: b =>
            {
                b.Source = source;
                b.TotalAmount = total;
                b.CancellationFeeAmount = fee;
                b.CancellationFeeTax = tax;
            });

        var first = await Book(DayStart(day), BookingStatus.Confirmed);
        await Book(DayStart(day).AddHours(2), BookingStatus.Completed, BookingSource.Website, 2000m);
        await Book(DayStart(day).AddHours(3), BookingStatus.Pending, BookingSource.Website, 500m);
        await Book(DayStart(day).AddHours(4), BookingStatus.Cancelled, total: 3000m, fee: 100m, tax: 14m);
        await Book(DayStart(day).AddHours(5), BookingStatus.NoShow, total: 3000m, fee: 200m, tax: 28m);
        await Book(DayStart(day).AddHours(6), BookingStatus.Expired, total: 3000m);
        var last = await Book(DayEnd(day.AddDays(1)).AddMinutes(-1), BookingStatus.PickedUp, total: 700m);
        await Book(DayEnd(day.AddDays(1)), BookingStatus.Confirmed); // the day after the range
        await Book(DayStart(day).AddMinutes(-1), BookingStatus.Confirmed); // the day before

        var report = (await Service().BookingsAsync(new(day, day.AddDays(1)), new PageRequest(1, 5))).Value;

        Assert.Equal(7, report.Summary.Count);
        Assert.Equal(1, report.Summary.ByStatus.Single(s => s.Key == BookingStatus.Cancelled).Count);
        Assert.Equal(2, report.Summary.BySource.Single(s => s.Key == BookingSource.Website).Count);
        Assert.Equal(5, report.Summary.BySource.Single(s => s.Key == BookingSource.Staff).Count);
        Assert.Equal(1000m + 2000m + 500m + 700m, report.Summary.BookedValue);
        Assert.Equal(342m, report.Summary.CancellationFees); // fee plus tax, stored at cancellation (D24)
        Assert.Equal(7, report.Rows.TotalCount);
        Assert.Equal(5, report.Rows.Items.Count);
        Assert.Equal(first, report.Rows.Items[0].Id);
        Assert.Equal(114m, report.Rows.Items[3].CancellationFee);
        Assert.Null(report.Rows.Items[0].CancellationFee);

        // Without a page (CSV export): every row.
        var all = (await Service().BookingsAsync(new(day, day.AddDays(1)))).Value.Rows;
        Assert.Equal(7, all.Items.Count);
        Assert.Equal(last, all.Items[^1].Id);
    }

    [Fact]
    public async Task Revenue_report_lists_non_void_invoices_with_what_is_paid_on_each()
    {
        var day = Today.AddDays(230);
        var rental = await ReportTestRows.InvoiceAsync(_data, DayStart(day).AddHours(1), 1140m);
        var rentalBooking = await ReportTestRows.BookingOfInvoiceAsync(_data, rental);
        await ReportTestRows.PaymentAsync(_data, rentalBooking, 500m, Now, invoiceId: rental);
        await ReportTestRows.PaymentAsync(_data, rentalBooking, 300m, Now, PaymentKind.DepositApplied, invoiceId: rental);
        await ReportTestRows.PaymentAsync(_data, rentalBooking, 100m, Now, PaymentKind.Refund, invoiceId: rental);
        await ReportTestRows.PaymentAsync(_data, rentalBooking, 999m, Now, PaymentKind.Payment, PaymentMethod.Online, needsRefund: true, invoiceId: rental);
        await ReportTestRows.PaymentAsync(_data, rentalBooking, 2000m, Now, PaymentKind.Deposit); // held money, no invoice (D40)
        var fee = await ReportTestRows.InvoiceAsync(_data, DayStart(day.AddDays(2)), 228m, type: InvoiceType.CancellationFee);
        await ReportTestRows.InvoiceAsync(_data, DayStart(day).AddHours(2), 5000m, InvoiceStatus.Void);
        await ReportTestRows.InvoiceAsync(_data, DayEnd(day.AddDays(2)), 7000m); // after the range

        var report = (await Service().RevenueAsync(new(day, day.AddDays(2)))).Value;

        Assert.Equal(2, report.Summary.Count);
        Assert.Equal(1368m, report.Summary.Total);
        Assert.Equal(1140m, report.Summary.RentalTotal);
        Assert.Equal(228m, report.Summary.CancellationFeeTotal);
        Assert.Equal(700m, report.Summary.Paid);
        Assert.Equal(440m + 228m, report.Summary.Balance);
        var row = report.Rows.Items.Single(r => r.Id == rental);
        Assert.Equal((700m, 440m), (row.Paid, row.Balance));
        Assert.Equal(fee, report.Rows.Items[^1].Id);
        Assert.Equal(3, report.Summary.Daily.Count);
        Assert.Equal([1140m, 0m, 228m], report.Summary.Daily.Select(d => d.Invoiced));
    }

    [Fact]
    public async Task Payments_report_totals_by_method_keeps_the_deposit_apart_and_never_counts_money_to_refund()
    {
        var day = Today.AddDays(260);
        var booking = await _data.RawBookingAsync(await _data.CarAsync(), await _data.CustomerAsync(), Now, Now.AddDays(1), BookingStatus.Completed);
        var at = DayStart(day).AddHours(9);
        await ReportTestRows.PaymentAsync(_data, booking, 1000m, at);
        await ReportTestRows.PaymentAsync(_data, booking, 400m, at, PaymentKind.Payment, PaymentMethod.Card);
        await ReportTestRows.PaymentAsync(_data, booking, 600m, at, PaymentKind.Payment, PaymentMethod.Online);
        await ReportTestRows.PaymentAsync(_data, booking, 150m, at, PaymentKind.Refund);
        await ReportTestRows.PaymentAsync(_data, booking, 2000m, at, PaymentKind.Deposit, PaymentMethod.Card);
        await ReportTestRows.PaymentAsync(_data, booking, 250m, at, PaymentKind.DepositApplied, PaymentMethod.Card);
        await ReportTestRows.PaymentAsync(_data, booking, 1750m, at, PaymentKind.DepositRefund, PaymentMethod.Card);
        await ReportTestRows.PaymentAsync(_data, booking, 333m, at, PaymentKind.Payment, PaymentMethod.Online, needsRefund: true);
        await ReportTestRows.PaymentAsync(_data, booking, 444m, at, PaymentKind.Payment, PaymentMethod.Online, PaymentStatus.Refunded);
        await ReportTestRows.PaymentAsync(_data, booking, 555m, at, PaymentKind.Payment, PaymentMethod.Online, PaymentStatus.Failed);
        await ReportTestRows.PaymentAsync(_data, booking, 666m, at, PaymentKind.Payment, PaymentMethod.Online, PaymentStatus.Pending);
        await ReportTestRows.PaymentAsync(_data, booking, 777m, DayEnd(day)); // the next day

        var report = (await Service().PaymentsAsync(new(day, day))).Value;
        var s = report.Summary;

        Assert.Equal(new PaymentMethodTotalsDto(PaymentMethod.Cash, 1000m, 0m, 150m, 850m), s.ByMethod.Single(m => m.Method == PaymentMethod.Cash));
        Assert.Equal(new PaymentMethodTotalsDto(PaymentMethod.Card, 400m, 250m, 0m, 650m), s.ByMethod.Single(m => m.Method == PaymentMethod.Card));
        Assert.Equal(new PaymentMethodTotalsDto(PaymentMethod.Online, 600m, 0m, 0m, 600m), s.ByMethod.Single(m => m.Method == PaymentMethod.Online));
        Assert.Equal(2100m, s.NetCollected);
        Assert.Equal((2000m, 250m, 1750m), (s.DepositCollected, s.DepositApplied, s.DepositReturned));
        Assert.Equal((333m, 444m), (s.NeedsRefundReceived, s.NeedsRefundGivenBack));
        Assert.Equal(9, report.Rows.TotalCount); // failed and pending rows moved no money
        Assert.DoesNotContain(report.Rows.Items, r => r.Amount is 555m or 666m or 777m);
    }

    [Fact]
    public async Task Utilization_measures_rented_and_maintenance_time_from_the_handovers_up_to_now()
    {
        // A 10-day range in the past; the measured hours come from the clock (a DST day is 23 or 25 hours, D52).
        var from = Today.AddDays(-300);
        var to = from.AddDays(9);
        var start = DayStart(from);
        var measured = (DayEnd(to) - start).TotalHours;

        var customer = await _data.CustomerAsync();
        var car = await _data.CarAsync();
        await RentalAsync(car, customer, start.AddHours(-12), start.AddHours(36)); // 36 h inside
        await RentalAsync(car, customer, start.AddHours(100), start.AddHours(124)); // 24 h
        await ReportTestRows.MaintenanceAsync(_data, car, start.AddHours(200), start.AddHours(210));

        var retired = await _data.CarAsync(isActive: false);
        await RentalAsync(retired, customer, start.AddHours(10), null); // still out: runs until now, clipped to the range
        var idleRetired = await _data.CarAsync(isActive: false);
        var openRepairCar = await _data.CarAsync();
        await ReportTestRows.MaintenanceAsync(_data, openRepairCar, start.AddHours(-5), null);

        var report = (await Service().UtilizationAsync(new(from, to))).Value;

        Assert.Equal(Math.Round(measured, 2), report.Summary.MeasuredHours);
        var row = report.Rows.Items.Single(r => r.CarId == car);
        Assert.Equal((2, 60d, 10d), (row.Rentals, row.RentedHours, row.MaintenanceHours));
        Assert.Equal(Math.Round((decimal)(60 / measured * 100), 1), row.UtilizationPercent);
        var out_ = report.Rows.Items.Single(r => r.CarId == retired);
        Assert.False(out_.IsActive);
        Assert.Equal(Math.Round(measured - 10, 2), out_.RentedHours);
        Assert.DoesNotContain(report.Rows.Items, r => r.CarId == idleRetired); // retired and unused: hidden (D32)
        Assert.Equal(Math.Round(measured, 2), report.Rows.Items.Single(r => r.CarId == openRepairCar).MaintenanceHours);

        // A range running into the future is measured only up to now.
        var future = (await Service().UtilizationAsync(new(Today, Today.AddDays(30)))).Value;
        Assert.Equal(Math.Round((Now - DayStart(Today)).TotalHours, 2), future.Summary.MeasuredHours, 1);
        var ahead = (await Service().UtilizationAsync(new(Today.AddDays(1), Today.AddDays(2)))).Value;
        Assert.Equal(0d, ahead.Summary.MeasuredHours);
        Assert.All(ahead.Rows.Items, r => Assert.Equal(0m, r.UtilizationPercent));
    }

    [Fact]
    public async Task Incidents_report_counts_by_severity_status_and_car()
    {
        var from = Today.AddDays(-400);
        var car = await _data.CarAsync();
        var other = await _data.CarAsync();
        await IncidentAsync(car, DayStart(from), IncidentSeverity.High, IncidentStatus.Open, 5000m);
        await IncidentAsync(car, DayStart(from).AddHours(5), IncidentSeverity.Low, IncidentStatus.Closed, null);
        await IncidentAsync(other, DayEnd(from.AddDays(1)).AddMinutes(-1), IncidentSeverity.Medium, IncidentStatus.UnderReview, 1200m);
        await IncidentAsync(other, DayEnd(from.AddDays(1)), IncidentSeverity.High, IncidentStatus.Open, 99m); // after the range

        var report = (await Service().IncidentsAsync(new(from, from.AddDays(1)))).Value;

        Assert.Equal(3, report.Summary.Count);
        Assert.Equal([1, 1, 1], report.Summary.BySeverity.Select(c => c.Count));
        Assert.Equal(1, report.Summary.ByStatus.Single(c => c.Key == IncidentStatus.Closed).Count);
        Assert.Equal(6200m, report.Summary.EstimatedCost);
        Assert.Equal((2, 5000m), (report.Summary.ByCar[0].Count, report.Summary.ByCar[0].EstimatedCost));
        Assert.Equal(IncidentSeverity.Medium, report.Rows.Items[^1].Severity);
    }

    private async Task RentalAsync(int car, int customer, DateTimeOffset pickedUp, DateTimeOffset? returned)
    {
        var id = await _data.RawBookingAsync(car, customer, pickedUp, returned ?? pickedUp.AddDays(1),
            returned is null ? BookingStatus.PickedUp : BookingStatus.Completed);
        await using var db = await _data.DbAsync();
        db.Handovers.Add(new Handover { BookingId = id, Type = HandoverType.Pickup, HandledAt = pickedUp, FuelLevel = FuelLevel.Full });
        if (returned is { } r)
        {
            db.Handovers.Add(new Handover { BookingId = id, Type = HandoverType.Return, HandledAt = r, FuelLevel = FuelLevel.Full });
        }

        await db.SaveChangesAsync();
    }

    private async Task IncidentAsync(int car, DateTimeOffset occurred, IncidentSeverity severity, IncidentStatus status, decimal? cost)
    {
        await using var db = await _data.DbAsync();
        db.Incidents.Add(new Incident
        {
            Number = $"T-{Guid.NewGuid():N}"[..20],
            CarId = car,
            OccurredAt = occurred,
            Description = "Test",
            Severity = severity,
            Status = status,
            EstimatedCost = cost,
        });
        await db.SaveChangesAsync();
    }

    private ReportService Service() => _core.CreateScope().ServiceProvider.GetRequiredService<ReportService>();
}
