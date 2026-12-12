using System.Collections.Concurrent;
using CarRental.Core.Alerts;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Data.Seed;
using CarRental.Core.Fleet;
using CarRental.Core.Handovers;
using CarRental.Core.Incidents;
using CarRental.Core.Maintenance;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Alerts;

/// <summary>Records what the alert interceptor and service publish (D72).</summary>
public sealed class RecordingAlertPublisher : IStaffAlertPublisher
{
    public ConcurrentQueue<StaffAlertPosted> Posted { get; } = new();

    public ConcurrentQueue<int> ReadChangedFor { get; } = new();

    void IStaffAlertPublisher.Posted(IReadOnlyList<StaffAlertPosted> alerts)
    {
        foreach (var alert in alerts)
        {
            Posted.Enqueue(alert);
        }
    }

    void IStaffAlertPublisher.ReadChanged(int userId) => ReadChangedFor.Enqueue(userId);

    public void Clear()
    {
        Posted.Clear();
        ReadChangedFor.Clear();
    }
}

/// <summary>Booking fixture with a recording alert publisher and one staff user per role (plus an inactive Admin).</summary>
public sealed class AlertFixture : IAsyncLifetime
{
    public CoreServicesFixture Core { get; } = new();

    public RecordingAlertPublisher Publisher { get; } = new();

    public BookingTestData Data { get; private set; } = default!;

    public Dictionary<string, int> Staff { get; } = [];

    public int InactiveAdmin { get; private set; }

    public int Renter { get; private set; }

    public async Task InitializeAsync()
    {
        Core.ConfigureServices = s => s.AddSingleton<IStaffAlertPublisher>(Publisher);
        await Core.InitializeAsync();
        await using (var scope = Core.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(isDevelopment: false);
            await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
        }

        Data = new BookingTestData(Core);
        await Data.SetOpsEmailsAsync(null); // alerts do not depend on operations emails
        foreach (var role in AppRoles.Staff)
        {
            Staff[role] = await UserAsync(role, active: true);
        }

        InactiveAdmin = await UserAsync(AppRoles.Admin, active: false);
        Renter = (await Data.RenterAsync()).UserId;
    }

    private async Task<int> UserAsync(string role, bool active)
    {
        await using var scope = Core.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"{role.ToLowerInvariant()}.{Guid.NewGuid():N}@test.local";
        var user = new ApplicationUser { UserName = email, Email = email, FullName = role, EmailConfirmed = true, IsActive = active };
        Assert.True((await users.CreateAsync(user, "Passw0rdX")).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return user.Id;
    }

    public Task DisposeAsync() => Core.DisposeAsync();
}

// One database per class; tests run one at a time.
public class StaffAlertTests : IClassFixture<AlertFixture>
{
    private static readonly string[] BookingDesk = [AppRoles.Admin, AppRoles.Operations, AppRoles.Reception];
    private static readonly string[] Money = [AppRoles.Admin, AppRoles.Accountant];
    private static readonly string[] Fleet = [AppRoles.Admin, AppRoles.Operations];

    private readonly AlertFixture _f;
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public StaffAlertTests(AlertFixture fixture)
    {
        _f = fixture;
        _data = fixture.Data;
        _core = fixture.Core;
        _data.ActAsStaff(AppRoles.Operations);
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    [Fact]
    public void Roles_map_matches_instructions()
    {
        Assert.Equal(BookingDesk, StaffAlertRoles.For(StaffAlertKind.BookingCreated));
        Assert.Equal(BookingDesk, StaffAlertRoles.For(StaffAlertKind.BookingPaidAwaitingConfirmation));
        Assert.Equal(BookingDesk, StaffAlertRoles.For(StaffAlertKind.BookingOverdue));
        Assert.Equal(Money, StaffAlertRoles.For(StaffAlertKind.PaymentNeedsRefund));
        Assert.Equal(Fleet, StaffAlertRoles.For(StaffAlertKind.MaintenanceOverlapsBookings));
        Assert.Equal(Fleet, StaffAlertRoles.For(StaffAlertKind.IncidentCreated));
    }

    [Fact]
    public async Task New_booking_alerts_the_booking_desk_only_without_ops_emails_and_publishes_after_commit()
    {
        _f.Publisher.Clear();
        var customer = await _data.LicensedCustomerAsync("alert.renter@test.local", c => c.FullName = "Mona Alert");
        var created = await _data.Bookings().CreateAsync(Request(await _data.CarAsync(), customer, _data.LocalAt(3, 10), _data.LocalAt(4, 10)));
        Assert.True(created.IsSuccess);

        var alerts = await AlertsAsync(a => a.BookingId == created.Value.Id);
        AssertRecipients(BookingDesk, alerts);
        var alert = alerts[0];
        Assert.Equal(StaffAlertKind.BookingCreated, alert.Kind);
        Assert.Equal("Mona Alert", alert.CustomerName);
        Assert.Equal("Toyota Corolla", alert.CarLabel);
        Assert.False(string.IsNullOrEmpty(alert.Plate));
        Assert.Null(alert.ReadAt);

        // No phone, email or address in what is stored (D72).
        await using (var db = await _data.DbAsync())
        {
            var c = await db.Customers.SingleAsync(x => x.Id == customer);
            foreach (var value in alerts.SelectMany(a => new[] { a.Number, a.CustomerName, a.CarLabel }))
            {
                Assert.DoesNotContain(c.Phone, value ?? string.Empty);
                Assert.DoesNotContain("@", value ?? string.Empty);
            }
        }

        // Published once, after commit, for exactly the rows written.
        Assert.Equal(alerts.Select(a => (a.UserId, a.Id)).Order(), _f.Publisher.Posted.Select(p => (p.UserId, p.AlertId)).Order());
    }

    [Fact]
    public async Task A_refused_booking_writes_and_publishes_no_alert()
    {
        var car = await _data.CarAsync();
        var customer = await _data.LicensedCustomerAsync();
        Assert.True((await _data.Bookings().CreateAsync(Request(car, customer, _data.LocalAt(5, 10), _data.LocalAt(6, 10)))).IsSuccess);
        var before = await CountAllAsync();
        _f.Publisher.Clear();

        var refused = await _data.Bookings().CreateAsync(Request(car, customer, _data.LocalAt(5, 12), _data.LocalAt(6, 12)));

        Assert.True(refused.IsFailure);
        Assert.Equal(before, await CountAllAsync());
        Assert.Empty(_f.Publisher.Posted);
    }

    [Fact]
    public async Task Paid_pending_booking_alerts_the_booking_desk()
    {
        var id = await _data.RawBookingAsync(await _data.CarAsync(), await _data.LicensedCustomerAsync(), Now.AddDays(3), Now.AddDays(4),
            BookingStatus.Pending, expiresAt: Now.AddMinutes(20));
        await using (var db = await _data.DbAsync())
        {
            var booking = await db.Bookings.SingleAsync(b => b.Id == id);
            await _data.Bookings().OnRequiredPaymentReceivedAsync(db, booking);
            await db.SaveChangesAsync();
        }

        var alerts = await AlertsAsync(a => a.BookingId == id);
        AssertRecipients(BookingDesk, alerts);
        Assert.All(alerts, a => Assert.Equal(StaffAlertKind.BookingPaidAwaitingConfirmation, a.Kind));
    }

    [Fact]
    public async Task Refund_needed_alerts_admin_and_accountant_with_the_amount()
    {
        var id = await _data.RawBookingAsync(await _data.CarAsync(), await _data.LicensedCustomerAsync(), Now.AddDays(7), Now.AddDays(8), BookingStatus.Cancelled);
        await using (var db = await _data.DbAsync())
        {
            var booking = await db.Bookings.SingleAsync(b => b.Id == id);
            await _data.Bookings().NotifyPaymentNeedsRefundAsync(db, booking, 1234.5m);
            await db.SaveChangesAsync();
        }

        var alerts = await AlertsAsync(a => a.BookingId == id);
        AssertRecipients(Money, alerts);
        Assert.All(alerts, a => Assert.Equal(1234.5m, a.Amount));
    }

    [Fact]
    public async Task Overdue_alerts_the_booking_desk_once_per_booking()
    {
        var id = await _data.RawBookingAsync(await _data.CarAsync(), await _data.LicensedCustomerAsync(), Now.AddDays(-2), Now.AddMinutes(-90),
            BookingStatus.PickedUp, change: b =>
            {
                b.ConfirmedAt = Now.AddDays(-3);
                b.GraceMinutes = 0;
            });
        await using (var db = await _data.DbAsync())
        {
            db.Handovers.Add(new Handover { BookingId = id, Type = HandoverType.Pickup, Odometer = 10, FuelLevel = FuelLevel.Full, HandledAt = Now.AddDays(-2) });
            await db.SaveChangesAsync();
        }

        await SendRemindersAsync();
        await SendRemindersAsync();

        var alerts = await AlertsAsync(a => a.BookingId == id);
        AssertRecipients(BookingDesk, alerts);
        Assert.All(alerts, a => Assert.Equal(StaffAlertKind.BookingOverdue, a.Kind));
    }

    [Fact]
    public async Task Maintenance_overlap_alerts_admin_and_operations_with_the_count()
    {
        var carId = await _data.CarAsync();
        int recordId;
        await using (var db = await _data.DbAsync())
        {
            var car = await db.Cars.SingleAsync(c => c.Id == carId);
            var record = db.MaintenanceRecords.Add(new MaintenanceRecord { CarId = carId, Type = MaintenanceType.Repair, StartDate = Now }).Entity;
            await db.SaveChangesAsync();
            recordId = record.Id;
            await _core.CreateScope().ServiceProvider.GetRequiredService<MaintenanceService>().NotifyOverlapAsync(db, record, car, ["B-1", "B-2"]);
            await db.SaveChangesAsync();
        }

        var alerts = await AlertsAsync(a => a.MaintenanceRecordId == recordId);
        AssertRecipients(Fleet, alerts);
        Assert.All(alerts, a => Assert.Equal(2, a.Count));
    }

    [Fact]
    public async Task New_incident_alerts_admin_and_operations_and_edits_add_nothing()
    {
        var car = await _data.CarAsync();
        var incidents = _core.CreateScope().ServiceProvider.GetRequiredService<IncidentService>();
        var id = (await incidents.SaveAsync(new IncidentEditDto
        {
            CarId = car,
            OccurredLocal = _data.LocalAt(-1, 14, 30),
            Severity = IncidentSeverity.Medium,
            Description = "Scratch",
        })).Value;

        var alerts = await AlertsAsync(a => a.IncidentId == id);
        AssertRecipients(Fleet, alerts);
        Assert.All(alerts, a => Assert.Equal(StaffAlertKind.IncidentCreated, a.Kind));

        var edit = (await incidents.GetAsync(id)).Value.Form;
        edit.Location = "Gate 4";
        Assert.True((await incidents.SaveAsync(edit)).IsSuccess);
        Assert.Equal(alerts.Count, (await AlertsAsync(a => a.IncidentId == id)).Count);
    }

    [Fact]
    public async Task Interceptor_publishes_only_after_commit_and_nothing_on_rollback()
    {
        var user = _f.Staff[AppRoles.Reception];
        _f.Publisher.Clear();

        // No explicit transaction: published after the save.
        await using (var db = await _data.DbAsync())
        {
            db.StaffAlerts.Add(new StaffAlert { UserId = user, Kind = StaffAlertKind.BookingCreated, Number = "X-1" });
            await db.SaveChangesAsync();
        }

        Assert.Single(_f.Publisher.Posted);

        // Inside a transaction: nothing until the commit.
        _f.Publisher.Clear();
        await using (var db = await _data.DbAsync())
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.StaffAlerts.Add(new StaffAlert { UserId = user, Kind = StaffAlertKind.BookingCreated, Number = "X-2" });
            await db.SaveChangesAsync();
            Assert.Empty(_f.Publisher.Posted);
            await transaction.CommitAsync();
        }

        Assert.Single(_f.Publisher.Posted);

        // Rolled back: never published, never saved.
        _f.Publisher.Clear();
        await using (var db = await _data.DbAsync())
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.StaffAlerts.Add(new StaffAlert { UserId = user, Kind = StaffAlertKind.BookingCreated, Number = "X-3" });
            await db.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        Assert.Empty(_f.Publisher.Posted);
        Assert.Empty(await AlertsAsync(a => a.Number == "X-3"));
    }

    [Fact]
    public async Task Users_see_and_change_only_their_own_alerts()
    {
        var reception = _f.Staff[AppRoles.Reception];
        var operations = _f.Staff[AppRoles.Operations];
        var bookingId = await _data.RawBookingAsync(await _data.CarAsync(), await _data.LicensedCustomerAsync(), Now.AddDays(9), Now.AddDays(10), BookingStatus.Pending);
        var mine = await AddAsync(reception, bookingId);
        var theirs = await AddAsync(operations, bookingId);

        var service = ServiceAs(reception, AppRoles.Reception);
        var unread = await service.UnreadCountAsync();
        Assert.Contains(await service.LatestAsync(50), a => a.Id == mine);
        Assert.DoesNotContain(await service.LatestAsync(50), a => a.Id == theirs);
        Assert.Empty(await service.ByIdsAsync([theirs]));
        Assert.DoesNotContain((await service.ListAsync(new StaffAlertFilterDto { Page = new PageRequest(1, 100) })).Value.Items, a => a.Id == theirs);
        Assert.Equal(CommonErrors.NotFound, (await service.OpenAsync(theirs)).Errors[0].Code);

        // Open marks read, returns the target and tells the user's other tabs.
        _f.Publisher.Clear();
        var opened = await service.OpenAsync(mine);
        Assert.Equal(new StaffAlertTargetDto(StaffAlertTargetType.Booking, bookingId), opened.Value);
        Assert.Equal(unread - 1, await service.UnreadCountAsync());
        Assert.Equal([reception], _f.Publisher.ReadChangedFor);

        // Mark all as read: only the user's own rows.
        Assert.True((await service.MarkAllReadAsync()).IsSuccess);
        Assert.Equal(0, await service.UnreadCountAsync());
        Assert.Null((await AlertsAsync(a => a.Id == theirs))[0].ReadAt);
        Assert.Contains((await service.ListAsync(new StaffAlertFilterDto { UnreadOnly = false })).Value.Items, a => a.IsRead);
        Assert.Empty((await service.ListAsync(new StaffAlertFilterDto { UnreadOnly = true })).Value.Items);

        // Renters and visitors get nothing.
        var renter = ServiceAs(_f.Renter, AppRoles.Customer);
        Assert.Equal(0, await renter.UnreadCountAsync());
        Assert.Equal(CommonErrors.Forbidden, (await renter.ListAsync(new StaffAlertFilterDto())).Errors[0].Code);
        Assert.Equal(CommonErrors.Forbidden, (await renter.OpenAsync(mine)).Errors[0].Code);
    }

    [Fact]
    public async Task Mark_as_unread_and_read_change_only_the_users_own_row_and_the_count()
    {
        var operations = _f.Staff[AppRoles.Operations];
        var admin = _f.Staff[AppRoles.Admin];
        var bookingId = await _data.RawBookingAsync(await _data.CarAsync(), await _data.LicensedCustomerAsync(), Now.AddDays(13), Now.AddDays(14), BookingStatus.Pending);
        var mine = await AddAsync(operations, bookingId);
        var theirs = await AddAsync(admin, bookingId);
        var service = ServiceAs(operations, AppRoles.Operations);
        Assert.True((await service.MarkAllReadAsync()).IsSuccess);
        await ServiceAs(admin, AppRoles.Admin).MarkAllReadAsync();
        Assert.Equal(0, await service.UnreadCountAsync());

        // Mark as unread: the count rises and the user's other tabs are told.
        _f.Publisher.Clear();
        Assert.True((await service.SetReadAsync(mine, read: false)).IsSuccess);
        Assert.Equal(1, await service.UnreadCountAsync());
        Assert.Null((await AlertsAsync(a => a.Id == mine))[0].ReadAt);
        Assert.Equal([operations], _f.Publisher.ReadChangedFor);

        // Again: no change, nothing published.
        _f.Publisher.Clear();
        Assert.True((await service.SetReadAsync(mine, read: false)).IsSuccess);
        Assert.Empty(_f.Publisher.ReadChangedFor);

        // Another user's row: not found, left as it was.
        Assert.Equal(CommonErrors.NotFound, (await service.SetReadAsync(theirs, read: false)).Errors[0].Code);
        Assert.NotNull((await AlertsAsync(a => a.Id == theirs))[0].ReadAt);
        Assert.Equal(0, await ServiceAs(admin, AppRoles.Admin).UnreadCountAsync());

        // Opening it marks it read again; Mark as read does too.
        Assert.True((await service.OpenAsync(mine)).IsSuccess);
        Assert.Equal(0, await service.UnreadCountAsync());
        Assert.True((await service.SetReadAsync(mine, read: false)).IsSuccess);
        Assert.True((await service.SetReadAsync(mine, read: true)).IsSuccess);
        Assert.Equal(0, await service.UnreadCountAsync());

        // Renters cannot use it.
        Assert.Equal(CommonErrors.Forbidden, (await ServiceAs(_f.Renter, AppRoles.Customer).SetReadAsync(mine, read: false)).Errors[0].Code);
    }

    [Fact]
    public async Task Opening_an_alert_whose_target_was_deleted_says_so()
    {
        var accountant = _f.Staff[AppRoles.Accountant];
        var bookingId = await _data.RawBookingAsync(await _data.CarAsync(), await _data.LicensedCustomerAsync(), Now.AddDays(11), Now.AddDays(12), BookingStatus.Pending);
        var alert = await AddAsync(accountant, bookingId);
        await using (var db = await _data.DbAsync())
        {
            db.Bookings.Remove(await db.Bookings.SingleAsync(b => b.Id == bookingId)); // soft delete (D8)
            await db.SaveChangesAsync();
        }

        var result = await ServiceAs(accountant, AppRoles.Accountant).OpenAsync(alert);

        Assert.Equal(StaffAlertErrors.TargetGone, result.Errors[0].Code);
        Assert.NotNull((await AlertsAsync(a => a.Id == alert))[0].ReadAt);
    }

    [Fact]
    public async Task Clean_up_soft_deletes_alerts_older_than_90_days_and_they_never_show()
    {
        var user = _f.Staff[AppRoles.Admin];
        var old = await AddAsync(user, null);
        var recent = await AddAsync(user, null);
        await using (var db = await _data.DbAsync())
        {
            await db.StaffAlerts.Where(a => a.Id == old)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.CreatedAt, Now.AddDays(-StaffAlertService.RetentionDays - 1)));
        }

        var service = ServiceAs(user, AppRoles.Admin);
        var unreadBefore = await service.UnreadCountAsync();
        Assert.True(await service.CleanUpAsync() >= 1);

        await using (var db = await _data.DbAsync())
        {
            var row = await db.StaffAlerts.IgnoreQueryFilters().SingleAsync(a => a.Id == old);
            Assert.True(row.IsDeleted); // kept, with who got it and when it was read
            Assert.NotNull(row.DeletedAt);
            Assert.False((await db.StaffAlerts.IgnoreQueryFilters().SingleAsync(a => a.Id == recent)).IsDeleted);
        }

        Assert.Equal(unreadBefore - 1, await service.UnreadCountAsync());
        Assert.DoesNotContain(await service.LatestAsync(50), a => a.Id == old);
        Assert.Equal(CommonErrors.NotFound, (await service.OpenAsync(old)).Errors[0].Code);
    }

    private StaffAlertService ServiceAs(int userId, string role)
    {
        var user = new TestCurrentUser { UserId = userId };
        user.SetRoles(role);
        var sp = _core.CreateScope().ServiceProvider;
        return new StaffAlertService(sp.GetRequiredService<IDbContextFactory<CarRental.Core.Data.AppDbContext>>(), user, sp.GetRequiredService<IClock>(), _f.Publisher);
    }

    private async Task<long> AddAsync(int userId, int? bookingId)
    {
        await using var db = await _data.DbAsync();
        var alert = db.StaffAlerts.Add(new StaffAlert { UserId = userId, Kind = StaffAlertKind.BookingCreated, BookingId = bookingId, Number = "T-1" }).Entity;
        await db.SaveChangesAsync();
        return alert.Id;
    }

    private async Task<List<StaffAlert>> AlertsAsync(System.Linq.Expressions.Expression<Func<StaffAlert, bool>> where)
    {
        await using var db = await _data.DbAsync();
        return await db.StaffAlerts.AsNoTracking().Where(where).ToListAsync();
    }

    private async Task<int> CountAllAsync()
    {
        await using var db = await _data.DbAsync();
        return await db.StaffAlerts.CountAsync();
    }

    private void AssertRecipients(string[] roles, List<StaffAlert> alerts)
    {
        var expected = roles.Select(r => _f.Staff[r]).Order().ToList();
        Assert.Equal(expected, alerts.Select(a => a.UserId).Where(id => _f.Staff.ContainsValue(id) || id == _f.InactiveAdmin || id == _f.Renter).Order());
        Assert.DoesNotContain(alerts, a => a.UserId == _f.InactiveAdmin || a.UserId == _f.Renter);
    }

    private async Task SendRemindersAsync()
    {
        await using var scope = _core.CreateScope();
        await scope.ServiceProvider.GetRequiredService<BookingReminderService>().SendDueAsync();
    }

    private static BookingRequestDto Request(int carId, int customerId, DateTime pickup, DateTime ret) => new()
    {
        CarId = carId,
        CustomerId = customerId,
        PickupLocal = pickup,
        ReturnLocal = ret,
    };
}
