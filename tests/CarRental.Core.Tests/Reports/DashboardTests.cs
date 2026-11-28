using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Maintenance;
using CarRental.Core.Notifications;
using CarRental.Core.Reports;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Reports;

/// <summary>Rows written straight to the database for dashboard and report tests.</summary>
internal static class ReportTestRows
{
    /// <summary>An invoice on a new booking of its own (a booking has one non-void invoice, D39).</summary>
    public static async Task<int> InvoiceAsync(BookingTestData data, DateTimeOffset issued, decimal total,
        InvoiceStatus status = InvoiceStatus.Issued, InvoiceType type = InvoiceType.Rental)
    {
        var bookingId = await data.RawBookingAsync(await data.CarAsync(), await data.CustomerAsync(), issued, issued.AddDays(1), BookingStatus.Completed);
        await using var db = await data.DbAsync();
        var invoice = new Invoice
        {
            Number = $"T-{Guid.NewGuid():N}"[..20],
            Type = type,
            Status = status,
            BookingId = bookingId,
            CustomerId = (await db.Bookings.SingleAsync(b => b.Id == bookingId)).CustomerId,
            CustomerName = "Renter",
            IssueDate = issued,
            Subtotal = total,
            Total = total,
            VoidedAt = status == InvoiceStatus.Void ? issued : null,
            VoidCause = status == InvoiceStatus.Void ? InvoiceVoidCause.Correction : null,
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        return invoice.Id;
    }

    public static async Task PaymentAsync(BookingTestData data, int bookingId, decimal amount, DateTimeOffset paidAt,
        PaymentKind kind = PaymentKind.Payment, PaymentMethod method = PaymentMethod.Cash,
        PaymentStatus status = PaymentStatus.Succeeded, bool needsRefund = false, int? invoiceId = null)
    {
        await using var db = await data.DbAsync();
        db.Payments.Add(new Payment
        {
            BookingId = bookingId,
            InvoiceId = invoiceId,
            Amount = amount,
            Kind = kind,
            Method = method,
            Status = status,
            PaidAt = paidAt,
            NeedsRefund = needsRefund,
        });
        await db.SaveChangesAsync();
    }

    public static async Task<int> BookingOfInvoiceAsync(BookingTestData data, int invoiceId)
    {
        await using var db = await data.DbAsync();
        return await db.Invoices.Where(i => i.Id == invoiceId).Select(i => i.BookingId).SingleAsync();
    }

    public static async Task<int> MaintenanceAsync(BookingTestData data, int carId, DateTimeOffset start, DateTimeOffset? end,
        MaintenanceType type = MaintenanceType.Repair)
    {
        await using var db = await data.DbAsync();
        var record = new MaintenanceRecord { CarId = carId, Type = type, StartDate = start, EndDate = end };
        db.MaintenanceRecords.Add(record);
        await db.SaveChangesAsync();
        return record.Id;
    }

    public static async Task SetCreatedAtAsync(BookingTestData data, int bookingId, DateTimeOffset createdAt)
    {
        await using var db = await data.DbAsync();
        await db.Bookings.Where(b => b.Id == bookingId).ExecuteUpdateAsync(s => s.SetProperty(b => b.CreatedAt, createdAt));
    }
}

// Lists of the dashboard (Instructions §5, D31, D44, D45, D50). Shares one database with the other tests of
// the class, so each test checks its own bookings by id; counts and money are in DashboardMoneyTests.
public class DashboardTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public DashboardTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff(AppRoles.Admin);
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    [Fact]
    public async Task A_renter_or_a_user_without_a_role_is_refused()
    {
        _core.CurrentUser.SetRoles(AppRoles.Customer);
        Assert.Contains((await GetAsync()).Errors, e => e.Code == CommonErrors.Forbidden);
        _core.CurrentUser.SetRoles();
        Assert.Contains((await GetAsync()).Errors, e => e.Code == CommonErrors.Forbidden);
    }

    [Fact]
    public async Task Today_lists_confirmed_pickups_and_due_returns_of_the_company_local_day()
    {
        var customer = await _data.CustomerAsync();
        var (start, end) = _data.Clock.GetUtcRange(_data.Clock.Today);
        var firstMinute = await _data.RawBookingAsync(await _data.CarAsync(), customer, start, start.AddDays(2), BookingStatus.Confirmed);
        var lastMinute = await _data.RawBookingAsync(await _data.CarAsync(), customer, end.AddMinutes(-1), end.AddDays(2), BookingStatus.Confirmed);
        var tomorrow = await _data.RawBookingAsync(await _data.CarAsync(), customer, end, end.AddDays(2), BookingStatus.Confirmed);
        var pending = await _data.RawBookingAsync(await _data.CarAsync(), customer, start.AddHours(12), end.AddDays(2), BookingStatus.Pending);
        var lapsed = await _data.RawBookingAsync(await _data.CarAsync(), customer, start.AddHours(12), end.AddDays(2),
            BookingStatus.Confirmed, expiresAt: Now.AddMinutes(-1));
        var returning = await _data.RawBookingAsync(await _data.CarAsync(), customer, start.AddDays(-3), end.AddMinutes(-1), BookingStatus.PickedUp);
        var returnsTomorrow = await _data.RawBookingAsync(await _data.CarAsync(), customer, start.AddDays(-3), end, BookingStatus.PickedUp);

        var dashboard = (await GetAsync()).Value;

        Assert.Equal(_data.Clock.Today, dashboard.Today);
        var pickups = dashboard.PickupsToday!.Select(b => b.Id).ToList();
        Assert.Contains(firstMinute, pickups);
        Assert.Contains(lastMinute, pickups);
        Assert.DoesNotContain(tomorrow, pickups);
        Assert.DoesNotContain(pending, pickups);
        Assert.DoesNotContain(lapsed, pickups); // no longer holds the car (D51)
        var returns = dashboard.ReturnsToday!.Select(b => b.Id).ToList();
        Assert.Contains(returning, returns);
        Assert.DoesNotContain(returnsTomorrow, returns);
        var shown = dashboard.PickupsToday!.Single(b => b.Id == firstMinute);
        Assert.StartsWith("Toyota Corolla", shown.CarName);
        Assert.False(string.IsNullOrEmpty(shown.Number));
    }

    [Fact]
    public async Task Overdue_uses_the_saved_grace_and_flags_the_next_booking_at_risk()
    {
        var customer = await _data.CustomerAsync();
        var inGraceCar = await _data.CarAsync();
        var inGrace = await _data.RawBookingAsync(inGraceCar, customer, Now.AddDays(-2), Now.AddMinutes(-30), BookingStatus.PickedUp,
            change: b => b.GraceMinutes = 60);

        var riskCar = await _data.CarAsync();
        var late = await _data.RawBookingAsync(riskCar, customer, Now.AddDays(-2), Now.AddHours(-2), BookingStatus.PickedUp,
            change: b => b.GraceMinutes = 60);
        await _data.RawBookingAsync(riskCar, customer, Now.AddHours(1), Now.AddHours(5), BookingStatus.Pending,
            expiresAt: Now.AddMinutes(-5)); // lapsed: holds nothing
        var nextSoon = await _data.RawBookingAsync(riskCar, customer, Now.AddHours(10), Now.AddDays(2), BookingStatus.Confirmed);
        await _data.RawBookingAsync(riskCar, customer, Now.AddHours(12), Now.AddDays(3), BookingStatus.Cancelled);

        var safeCar = await _data.CarAsync();
        var lateSafe = await _data.RawBookingAsync(safeCar, customer, Now.AddDays(-2), Now.AddMinutes(-20), BookingStatus.PickedUp,
            change: b => b.GraceMinutes = 0);
        var nextLater = await _data.RawBookingAsync(safeCar, customer, Now.AddDays(3), Now.AddDays(4), BookingStatus.Pending);

        // Pickup minus turnaround (60) lands just inside / just outside the 24-hour window.
        var edgeCar = await _data.CarAsync();
        await _data.RawBookingAsync(edgeCar, customer, Now.AddDays(-2), Now.AddHours(-3), BookingStatus.PickedUp, change: b => b.GraceMinutes = 0);
        var edgeNext = await _data.RawBookingAsync(edgeCar, customer, Now.AddHours(25).AddMinutes(-1), Now.AddDays(3), BookingStatus.Confirmed);

        var overdue = (await GetAsync()).Value.Overdue!;

        Assert.DoesNotContain(overdue, o => o.Booking.Id == inGrace);
        var risky = overdue.Single(o => o.Booking.Id == late);
        Assert.Equal(nextSoon, risky.NextBooking?.Id);
        Assert.True(risky.AtRisk);
        var safe = overdue.Single(o => o.Booking.Id == lateSafe);
        Assert.Equal(nextLater, safe.NextBooking?.Id);
        Assert.False(safe.AtRisk);
        Assert.True(overdue.Single(o => o.NextBooking?.Id == edgeNext).AtRisk);
    }

    [Fact]
    public async Task Overdue_without_a_next_booking_is_listed_but_not_at_risk()
    {
        var customer = await _data.CustomerAsync();
        var id = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddDays(-2), Now.AddHours(-5), BookingStatus.PickedUp);

        var row = (await GetAsync()).Value.Overdue!.Single(o => o.Booking.Id == id);

        Assert.Null(row.NextBooking);
        Assert.False(row.AtRisk);
    }

    [Fact]
    public async Task Paid_pending_requests_are_always_listed_and_unpaid_ones_only_when_old()
    {
        var customer = await _data.CustomerAsync();
        var paidNew = await PendingAsync(customer);
        await ReportTestRows.PaymentAsync(_data, paidNew, 1140m, Now);
        var paidOld = await PendingAsync(customer, createdHoursAgo: 30);
        await ReportTestRows.PaymentAsync(_data, paidOld, 1140m, Now.AddHours(-29));
        var unpaidNew = await PendingAsync(customer, createdHoursAgo: 23);
        var unpaidOld = await PendingAsync(customer, createdHoursAgo: 25);
        var partlyPaidOld = await PendingAsync(customer, createdHoursAgo: 25);
        await ReportTestRows.PaymentAsync(_data, partlyPaidOld, 500m, Now.AddHours(-20));
        var refundedOld = await PendingAsync(customer, createdHoursAgo: 25);
        await ReportTestRows.PaymentAsync(_data, refundedOld, 1140m, Now.AddHours(-20));
        await ReportTestRows.PaymentAsync(_data, refundedOld, 1140m, Now.AddHours(-19), PaymentKind.Refund);
        var flaggedOld = await PendingAsync(customer, createdHoursAgo: 25);
        await ReportTestRows.PaymentAsync(_data, flaggedOld, 1140m, Now.AddHours(-20), PaymentKind.Payment, PaymentMethod.Online, needsRefund: true);
        var awaitingOnline = await PendingAsync(customer, createdHoursAgo: 25, expiresAt: Now.AddMinutes(10));

        var dashboard = (await GetAsync()).Value;
        var paid = dashboard.PaidPending!;
        var old = dashboard.OldPending!;

        Assert.False(paid.Single(p => p.Booking.Id == paidNew).IsOld);
        Assert.Equal(1140m, paid.Single(p => p.Booking.Id == paidNew).Paid);
        Assert.True(paid.Single(p => p.Booking.Id == paidOld).IsOld);
        Assert.DoesNotContain(old, p => p.Booking.Id == paidOld);
        Assert.DoesNotContain(old, p => p.Booking.Id == unpaidNew);
        Assert.DoesNotContain(paid, p => p.Booking.Id == unpaidNew);
        Assert.Contains(old, p => p.Booking.Id == unpaidOld);
        Assert.Equal(500m, old.Single(p => p.Booking.Id == partlyPaidOld).Paid); // below the total required (D23)
        Assert.Contains(old, p => p.Booking.Id == refundedOld);
        Assert.Contains(old, p => p.Booking.Id == flaggedOld); // NeedsRefund money counts toward nothing (D45)
        Assert.DoesNotContain(paid.Concat(old), p => p.Booking.Id == awaitingOnline); // expires on its own (D44)
    }

    [Fact]
    public async Task The_advance_is_enough_for_a_paid_pending_request()
    {
        await _data.UpdateSettingsAsync(s =>
        {
            s.OnlinePaymentAmount = OnlinePaymentAmount.Advance;
            s.AdvancePercent = 30;
        });
        try
        {
            var customer = await _data.CustomerAsync();
            var advance = await PendingAsync(customer);
            await ReportTestRows.PaymentAsync(_data, advance, 342m, Now); // 30 % of 1140
            var below = await PendingAsync(customer, createdHoursAgo: 25);
            await ReportTestRows.PaymentAsync(_data, below, 341.99m, Now);

            var dashboard = (await GetAsync()).Value;

            Assert.Contains(dashboard.PaidPending!, p => p.Booking.Id == advance);
            Assert.Contains(dashboard.OldPending!, p => p.Booking.Id == below);
        }
        finally
        {
            await _data.UpdateSettingsAsync(s =>
            {
                s.OnlinePaymentAmount = OnlinePaymentAmount.Total;
                s.AdvancePercent = 0;
            });
        }
    }

    [Fact]
    public async Task Online_money_to_refund_is_listed_until_it_is_refunded()
    {
        var customer = await _data.CustomerAsync("Flagged Renter");
        var booking = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddDays(3), Now.AddDays(4), BookingStatus.Cancelled);
        await ReportTestRows.PaymentAsync(_data, booking, 777m, Now.AddHours(-1), PaymentKind.Payment, PaymentMethod.Online, needsRefund: true);
        await ReportTestRows.PaymentAsync(_data, booking, 888m, Now.AddHours(-2), PaymentKind.Payment, PaymentMethod.Online, PaymentStatus.Refunded);

        var rows = (await GetAsync()).Value.NeedsRefund!.Where(r => r.BookingId == booking).ToList();

        var row = Assert.Single(rows);
        Assert.Equal(777m, row.Amount);
        Assert.Equal("Flagged Renter", row.CustomerName);
    }

    [Fact]
    public async Task Held_bookings_overlapped_by_maintenance_are_listed_with_the_turnaround()
    {
        var customer = await _data.CustomerAsync();
        var car = await _data.CarAsync();
        var hit = await _data.RawBookingAsync(car, customer, Now.AddDays(2), Now.AddDays(3), BookingStatus.Confirmed);
        var pendingHit = await _data.RawBookingAsync(car, customer, Now.AddDays(5), Now.AddDays(6), BookingStatus.Pending);
        var lapsed = await _data.RawBookingAsync(car, customer, Now.AddDays(5), Now.AddDays(6), BookingStatus.Pending, expiresAt: Now.AddMinutes(-1));
        var cancelled = await _data.RawBookingAsync(car, customer, Now.AddDays(2), Now.AddDays(3), BookingStatus.Cancelled);
        await ReportTestRows.MaintenanceAsync(_data, car, Now.AddDays(1), null); // open: blocks everything after its start

        var otherCar = await _data.CarAsync();
        var turnaroundHit = await _data.RawBookingAsync(otherCar, customer, Now.AddDays(2), Now.AddDays(3), BookingStatus.Confirmed);
        var clear = await _data.RawBookingAsync(otherCar, customer, Now.AddDays(10), Now.AddDays(11), BookingStatus.Confirmed);
        // Ends 30 minutes before the pickup: inside the 60-minute turnaround (D41).
        await ReportTestRows.MaintenanceAsync(_data, otherCar, Now.AddDays(1), Now.AddDays(2).AddMinutes(-30), MaintenanceType.Service);
        // Ends exactly one turnaround before the next pickup: no conflict.
        await ReportTestRows.MaintenanceAsync(_data, otherCar, Now.AddDays(9), Now.AddDays(10).AddMinutes(-60), MaintenanceType.Inspection);

        var rows = (await GetAsync()).Value.MaintenanceOverlaps!;

        var first = rows.Single(r => r.Booking.Id == hit);
        Assert.Equal(MaintenanceType.Repair, first.MaintenanceType);
        Assert.Null(first.MaintenanceEnd);
        Assert.Contains(rows, r => r.Booking.Id == pendingHit);
        Assert.DoesNotContain(rows, r => r.Booking.Id == lapsed);
        Assert.DoesNotContain(rows, r => r.Booking.Id == cancelled);
        Assert.Equal(MaintenanceType.Service, rows.Single(r => r.Booking.Id == turnaroundHit).MaintenanceType);
        Assert.DoesNotContain(rows, r => r.Booking.Id == clear);

        // Moved to another car (D43): it leaves the list.
        var freeCar = await _data.CarAsync();
        await using (var db = await _data.DbAsync())
        {
            await db.Bookings.Where(b => b.Id == hit).ExecuteUpdateAsync(s => s.SetProperty(b => b.CarId, freeCar));
        }

        Assert.DoesNotContain((await GetAsync()).Value.MaintenanceOverlaps!, r => r.Booking.Id == hit);
    }

    [Theory]
    [InlineData(AppRoles.Admin, true, true, true, true, true)]
    [InlineData(AppRoles.Operations, true, false, true, true, false)]
    [InlineData(AppRoles.Accountant, false, true, true, false, false)]
    [InlineData(AppRoles.Reception, true, false, false, false, false)]
    public async Task Each_role_sees_its_sections(string role, bool operations, bool money, bool needsRefund, bool maintenance, bool failed)
    {
        _core.CurrentUser.SetRoles(role);

        var dashboard = (await GetAsync()).Value;

        Assert.Equal(operations, dashboard.ShowsOperations);
        Assert.Equal(operations, dashboard.PickupsToday is not null);
        Assert.Equal(operations, dashboard.ReturnsToday is not null);
        Assert.Equal(operations, dashboard.Fleet is not null);
        Assert.Equal(operations, dashboard.Overdue is not null);
        Assert.Equal(operations, dashboard.PaidPending is not null);
        Assert.Equal(operations, dashboard.OldPending is not null);
        Assert.Equal(money, dashboard.ShowsMoney);
        Assert.Equal(money, dashboard.Revenue is not null);
        Assert.Equal(needsRefund, dashboard.NeedsRefund is not null);
        Assert.Equal(maintenance, dashboard.MaintenanceOverlaps is not null);
        Assert.Equal(failed, dashboard.FailedNotifications is not null);
    }

    private async Task<int> PendingAsync(int customer, int createdHoursAgo = 0, DateTimeOffset? expiresAt = null)
    {
        var id = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddDays(5), Now.AddDays(6), BookingStatus.Pending,
            expiresAt: expiresAt, change: b => b.TotalAmount = 1140m);
        if (createdHoursAgo > 0)
        {
            await ReportTestRows.SetCreatedAtAsync(_data, id, Now.AddHours(-createdHoursAgo));
        }

        return id;
    }

    private async Task<Result<DashboardDto>> GetAsync()
    {
        await using var scope = _core.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DashboardService>().GetAsync();
    }
}

// Counts and money of the dashboard: its own database, so totals are exact.
public class DashboardMoneyTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public DashboardMoneyTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff(AppRoles.Admin);
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    [Fact]
    public async Task Revenue_counts_non_void_invoices_and_money_paid_toward_invoices_by_local_day()
    {
        var today = _data.Clock.Today;
        var (start, end) = _data.Clock.GetUtcRange(today);
        var booking = await _data.RawBookingAsync(await _data.CarAsync(), await _data.CustomerAsync(), Now, Now.AddDays(1), BookingStatus.Confirmed);

        await ReportTestRows.InvoiceAsync(_data, start, 1000m);
        await ReportTestRows.InvoiceAsync(_data, end.AddMinutes(-1), 250m, type: InvoiceType.CancellationFee);
        await ReportTestRows.InvoiceAsync(_data, start.AddHours(1), 9999m, InvoiceStatus.Void);
        await ReportTestRows.InvoiceAsync(_data, start.AddMinutes(-1), 300m); // yesterday
        await ReportTestRows.InvoiceAsync(_data, start.AddDays(-40), 5000m); // outside the window and the month

        await ReportTestRows.PaymentAsync(_data, booking, 600m, start.AddMinutes(1));
        await ReportTestRows.PaymentAsync(_data, booking, 100m, start.AddMinutes(2), PaymentKind.DepositApplied, PaymentMethod.Card);
        await ReportTestRows.PaymentAsync(_data, booking, 50m, start.AddMinutes(3), PaymentKind.Refund);
        await ReportTestRows.PaymentAsync(_data, booking, 2000m, start.AddMinutes(4), PaymentKind.Deposit); // held money (D40)
        await ReportTestRows.PaymentAsync(_data, booking, 300m, start.AddMinutes(5), PaymentKind.DepositRefund);
        await ReportTestRows.PaymentAsync(_data, booking, 400m, start.AddMinutes(6), PaymentKind.Payment, PaymentMethod.Online, needsRefund: true);
        await ReportTestRows.PaymentAsync(_data, booking, 400m, start.AddMinutes(7), PaymentKind.Payment, PaymentMethod.Online, PaymentStatus.Failed);
        await ReportTestRows.PaymentAsync(_data, booking, 400m, start.AddMinutes(8), PaymentKind.Payment, PaymentMethod.Online, PaymentStatus.Pending);
        await ReportTestRows.PaymentAsync(_data, booking, 70m, start.AddMinutes(-1)); // yesterday

        var revenue = (await GetAsync()).Value.Revenue!;

        Assert.Equal(new RevenueDayDto(today, 1250m, 650m), revenue.Today);
        Assert.Equal(30, revenue.Last30Days.Count);
        Assert.Equal(today.AddDays(-29), revenue.Last30Days[0].Day);
        Assert.Equal(today, revenue.Last30Days[^1].Day);
        Assert.Equal(new RevenueDayDto(today.AddDays(-1), 300m, 70m), revenue.Last30Days[^2]);
        Assert.Equal(1550m, revenue.Last30Days.Sum(d => d.Invoiced));
        var sameMonth = today.AddDays(-1).Month == today.Month;
        Assert.Equal(sameMonth ? 1550m : 1250m, revenue.MonthInvoiced);
        Assert.Equal(sameMonth ? 720m : 650m, revenue.MonthCollected);
    }

    [Fact]
    public async Task Fleet_counts_active_cars_by_status_and_failed_notifications_are_counted()
    {
        await _data.CarAsync(status: CarStatus.OutOfService);
        await _data.CarAsync(status: CarStatus.Rented);
        await _data.CarAsync(status: CarStatus.Rented);
        await _data.CarAsync(status: CarStatus.Rented, isActive: false); // retired: hidden everywhere (D32)
        var before = (await GetAsync()).Value;
        await using (var db = await _data.DbAsync())
        {
            foreach (var status in new[] { NotificationStatus.Failed, NotificationStatus.Failed, NotificationStatus.Sent, NotificationStatus.Pending })
            {
                db.Notifications.Add(new Notification
                {
                    Channel = NotificationChannel.Email, Recipient = "x@test.local", Subject = "s", Body = "b",
                    TemplateKey = NotificationTemplateKeys.BookingCreated, Language = "en", Status = status,
                });
            }

            await db.SaveChangesAsync();
        }

        var dashboard = (await GetAsync()).Value;

        Assert.Equal(Enum.GetValues<CarStatus>().Length, dashboard.Fleet!.Count);
        Assert.Equal(1, dashboard.Fleet!.Single(f => f.Status == CarStatus.OutOfService).Count);
        Assert.Equal(2, dashboard.Fleet!.Single(f => f.Status == CarStatus.Rented).Count);
        Assert.Equal(before.FailedNotifications + 2, dashboard.FailedNotifications);
    }

    private async Task<Result<DashboardDto>> GetAsync()
    {
        await using var scope = _core.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DashboardService>().GetAsync();
    }
}

// Local-day boundaries across a DST change: moves the clock months ahead, so it has its own database.
public class DashboardDstTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public DashboardDstTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff(AppRoles.Accountant);
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    [Fact]
    public async Task Revenue_days_follow_the_company_clock_across_a_DST_change()
    {
        // Move the clock past the next offset change of the company zone, then put money on the last minute of
        // the change day and the first minute of the next one (the day is 23 or 25 real hours long, D52).
        var change = NextOffsetChange();
        _core.Time.Advance(change.AddDays(2) - Now);
        var changeDay = RevenueSeries.LocalDay(_data.Clock, change);
        var (dayStart, dayEnd) = _data.Clock.GetUtcRange(changeDay);
        Assert.NotEqual(TimeSpan.FromHours(24), dayEnd - dayStart);

        await ReportTestRows.InvoiceAsync(_data, dayStart, 11m);
        await ReportTestRows.InvoiceAsync(_data, dayEnd.AddMinutes(-1), 22m);
        await ReportTestRows.InvoiceAsync(_data, dayEnd, 44m);

        var days = (await GetAsync()).Value.Revenue!.Last30Days;

        Assert.Equal(33m, days.Single(d => d.Day == changeDay).Invoiced);
        Assert.Equal(44m, days.Single(d => d.Day == changeDay.AddDays(1)).Invoiced);
    }

    private DateTimeOffset NextOffsetChange()
    {
        var t = Now;
        var offset = _data.Clock.ToLocal(t).Offset;
        for (var i = 0; i < 24 * 800; i++)
        {
            t = t.AddHours(1);
            if (_data.Clock.ToLocal(t).Offset != offset)
            {
                return t;
            }
        }

        throw new InvalidOperationException("The company zone has no offset change in the next 800 days.");
    }

    private async Task<Result<DashboardDto>> GetAsync()
    {
        await using var scope = _core.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DashboardService>().GetAsync();
    }
}
