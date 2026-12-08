using CarRental.Core.Attachments;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Maintenance;
using CarRental.Core.Notifications;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Maintenance;

// Shares one database (and the settings row, turnaround 60 minutes) with xUnit running the tests one at a time.
public class MaintenanceTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public MaintenanceTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff(AppRoles.Operations);
    }

    [Fact]
    public async Task Record_blocks_new_bookings_for_its_period_with_the_turnaround()
    {
        var car = await _data.CarAsync();
        var customer = await _data.CustomerAsync();
        Assert.True((await SaveAsync(car, _data.LocalAt(10, 10), _data.LocalAt(12, 10))).IsSuccess);

        // Return 09:00 + 60-minute turnaround = 10:00 start: fits; 09:30 does not.
        Assert.True((await CreateAsync(car, customer, _data.LocalAt(8, 9), _data.LocalAt(10, 9))).IsSuccess);
        var other = await _data.CarAsync();
        await SaveAsync(other, _data.LocalAt(10, 10), _data.LocalAt(12, 10));
        Assert.Equal(BookingErrors.CarNotAvailable, (await CreateAsync(other, customer, _data.LocalAt(8, 9, 30), _data.LocalAt(10, 9, 30))).Errors.Single().Code);
        Assert.Equal(BookingErrors.CarNotAvailable, (await CreateAsync(other, customer, _data.LocalAt(12, 10, 30), _data.LocalAt(13, 11))).Errors.Single().Code);
        Assert.True((await CreateAsync(other, customer, _data.LocalAt(12, 11), _data.LocalAt(13, 11))).IsSuccess);
    }

    [Fact]
    public async Task Open_record_blocks_every_later_booking_until_closed()
    {
        var car = await _data.CarAsync();
        var customer = await _data.CustomerAsync();
        var id = (await SaveAsync(car, _data.LocalAt(-1, 10), null)).Value;

        Assert.Equal(BookingErrors.CarNotAvailable, (await CreateAsync(car, customer, _data.LocalAt(300, 10), _data.LocalAt(302, 10))).Errors.Single().Code);

        Assert.True((await Service().CloseAsync(id, await VersionAsync(id))).IsSuccess);
        var record = await LoadAsync(id);
        Assert.Equal(_core.Time.GetUtcNow(), record.EndDate);
        Assert.True((await CreateAsync(car, customer, _data.LocalAt(3, 10), _data.LocalAt(5, 10))).IsSuccess);
    }

    [Fact]
    public async Task Confirm_extend_and_reassign_are_blocked_by_maintenance()
    {
        var customer = await _data.LicensedCustomerAsync();

        var pendingCar = await _data.CarAsync();
        var pending = (await CreateAsync(pendingCar, customer, _data.LocalAt(3, 10), _data.LocalAt(5, 10))).Value.Id;
        Assert.True((await SaveAsync(pendingCar, _data.LocalAt(4, 10), _data.LocalAt(4, 18), acceptOverlap: true)).IsSuccess);
        Assert.Equal(BookingErrors.CarNotAvailable, (await _data.Bookings().ConfirmAsync(pending, await _data.VersionAsync(pending))).Errors.Single().Code);

        var car = await _data.CarAsync();
        var confirmed = (await CreateAsync(car, customer, _data.LocalAt(3, 10), _data.LocalAt(5, 10), confirmNow: true)).Value.Id;
        await SaveAsync(car, _data.LocalAt(7, 10), _data.LocalAt(8, 10));
        Assert.Equal(BookingErrors.CarNotAvailable, (await _data.Bookings().ExtendAsync(confirmed, _data.LocalAt(7, 10), await _data.VersionAsync(confirmed))).Errors.Single().Code);
        Assert.True((await _data.Bookings().ExtendAsync(confirmed, _data.LocalAt(7, 9), await _data.VersionAsync(confirmed))).IsSuccess);

        var target = await _data.CarAsync();
        await SaveAsync(target, _data.LocalAt(2, 10), null);
        Assert.Equal(BookingErrors.CarNotAvailable, (await _data.Bookings().ReassignAsync(confirmed, target, false, await _data.VersionAsync(confirmed))).Errors.Single().Code);
    }

    [Fact]
    public async Task Free_car_lists_and_busy_periods_include_maintenance()
    {
        var blocked = await _data.CarAsync();
        var free = await _data.CarAsync();
        await SaveAsync(blocked, _data.LocalAt(20, 10), _data.LocalAt(21, 10));

        var staffList = await _data.Bookings().AvailableCarsAsync(_data.LocalAt(20, 12), _data.LocalAt(22, 12));
        Assert.Contains(staffList.Value, c => c.Id == free);
        Assert.DoesNotContain(staffList.Value, c => c.Id == blocked);

        var (_, userId) = await _data.RenterAsync();
        _data.ActAsRenter(userId);
        try
        {
            var search = await _data.Bookings().SearchAsync(new CarSearchDto { PickupLocal = _data.LocalAt(20, 12), ReturnLocal = _data.LocalAt(22, 12) });
            Assert.True(search.IsSuccess, string.Join(",", search.Errors.Select(e => e.Code)));
            Assert.DoesNotContain(search.Value.Items, o => o.Car.Id == blocked);

            // Booking 25 → 26, maintenance 26 12:00 → open: the periods touch with the turnaround and merge;
            // an open record runs to the end of the 60-day window.
            _data.ActAsStaff(AppRoles.Operations);
            var customer = await _data.CustomerAsync();
            await CreateAsync(blocked, customer, _data.LocalAt(25, 10), _data.LocalAt(26, 10));
            await SaveAsync(blocked, _data.LocalAt(26, 12), null, acceptOverlap: true);
            _data.ActAsRenter(userId);

            var review = await _data.Bookings().ReviewAsync(blocked, null, null, false);
            Assert.True(review.IsSuccess, string.Join(",", review.Errors.Select(e => e.Code)));
            Assert.Equal(2, review.Value.BusyPeriods.Count);
            Assert.Equal((_data.LocalAt(20, 9), _data.LocalAt(21, 11)), (review.Value.BusyPeriods[0].FromLocal, review.Value.BusyPeriods[0].ToLocal));
            Assert.Equal(_data.LocalAt(25, 9), review.Value.BusyPeriods[1].FromLocal);
            Assert.Equal(_data.Clock.ToLocal(_core.Time.GetUtcNow().AddDays(60)).DateTime, review.Value.BusyPeriods[1].ToLocal);
        }
        finally
        {
            _data.ActAsStaff(AppRoles.Operations);
        }
    }

    [Fact]
    public async Task Overlapping_held_bookings_need_acceptance_and_email_operations_once()
    {
        await _data.SetOpsEmailsAsync("ops@test.local");
        var car = await _data.CarAsync();
        var customer = await _data.CustomerAsync();
        var held = await CreateAsync(car, customer, _data.LocalAt(5, 10), _data.LocalAt(6, 10));
        await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(7, 10)), _data.Utc(_data.LocalAt(8, 10)),
            BookingStatus.Pending, expiresAt: _core.Time.GetUtcNow().AddMinutes(-1)); // expired: does not count
        await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(9, 10)), _data.Utc(_data.LocalAt(10, 10)), BookingStatus.Cancelled);

        var form = Form(car, _data.LocalAt(4, 10), null);
        var refused = await Service().SaveAsync(form, acceptOverlap: false);
        Assert.Equal(MaintenanceErrors.OverlapsBookings, refused.Errors.Single().Code);
        Assert.Equal(new[] { held.Value.Number }, (await Service().NewlyOverlappedBookingsAsync(form)).Value);
        await using (var db = await _data.DbAsync())
        {
            Assert.False(await db.MaintenanceRecords.AnyAsync(m => m.CarId == car));
        }

        var saved = await Service().SaveAsync(form, acceptOverlap: true);
        Assert.True(saved.IsSuccess);
        Assert.Single(await EmailsAsync(saved.Value), n => n.Body.Contains(held.Value.Number) && n.Recipient == "ops@test.local"
            && n.Body.Contains($"href=\"{TestAccountLinkBuilder.BaseUrl}admin/maintenance\""));

        // Editing the notes keeps the same overlap: no new warning, no new email.
        var edit = (await Service().GetAsync(saved.Value)).Value.Form;
        edit.Notes = "Waiting for parts";
        Assert.True((await Service().SaveAsync(edit, acceptOverlap: false)).IsSuccess);
        Assert.Single(await EmailsAsync(saved.Value));
    }

    [Fact]
    public async Task Maintenance_and_a_booking_for_the_same_time_let_exactly_one_win()
    {
        for (var round = 0; round < 5; round++)
        {
            var car = await _data.CarAsync();
            var customer = await _data.CustomerAsync();

            var maintenance = Task.Run(async () => (Result)await Service().SaveAsync(Form(car, _data.LocalAt(15, 10), _data.LocalAt(16, 10)), acceptOverlap: false));
            var booking = Task.Run(async () => (Result)await CreateAsync(car, customer, _data.LocalAt(15, 12), _data.LocalAt(17, 12)));
            var results = await Task.WhenAll(maintenance, booking);

            Assert.Single(results, r => r.IsSuccess);
            Assert.Contains(results.Single(r => r.IsFailure).Errors.Single().Code, new[] { BookingErrors.CarNotAvailable, MaintenanceErrors.OverlapsBookings });
        }
    }

    [Fact]
    public async Task Validation_close_rules_and_stale_versions()
    {
        var car = await _data.CarAsync();
        Assert.Equal(MaintenanceErrors.EndNotAfterStart, (await SaveAsync(car, _data.LocalAt(3, 10), _data.LocalAt(3, 10))).Errors.Single().Code);
        Assert.Equal(MaintenanceErrors.CarNotFound, (await SaveAsync(await _data.CarAsync(isActive: false), _data.LocalAt(3, 10), null)).Errors.Single().Code);
        Assert.Equal(MaintenanceErrors.CarNotFound, (await SaveAsync(0, _data.LocalAt(3, 10), null)).Errors.Single().Code);

        var future = (await SaveAsync(car, _data.LocalAt(3, 10), null)).Value;
        Assert.Equal(MaintenanceErrors.CloseBeforeStart, (await Service().CloseAsync(future, await VersionAsync(future))).Errors.Single().Code);

        var done = (await SaveAsync(car, _data.LocalAt(-3, 10), _data.LocalAt(-2, 10))).Value;
        Assert.Equal(MaintenanceErrors.AlreadyClosed, (await Service().CloseAsync(done, await VersionAsync(done))).Errors.Single().Code);

        var open = (await SaveAsync(car, _data.LocalAt(-1, 10), null)).Value;
        var seen = await VersionAsync(open);
        var edit = (await Service().GetAsync(open)).Value.Form;
        edit.Cost = 750m;
        Assert.True((await Service().SaveAsync(edit, acceptOverlap: true)).IsSuccess); // someone else changed it
        Assert.Equal(CommonErrors.ConcurrencyConflict, (await Service().CloseAsync(open, seen)).Errors.Single().Code);
        edit.Cost = 900m; // the form still holds the old version
        Assert.Equal(CommonErrors.ConcurrencyConflict, (await Service().SaveAsync(edit, acceptOverlap: true)).Errors.Single().Code);
        Assert.Equal((750m, (DateTimeOffset?)null), ((await LoadAsync(open)).Cost, (await LoadAsync(open)).EndDate));
    }

    [Fact]
    public async Task Reception_views_only_and_accountant_has_no_access()
    {
        var car = await _data.CarAsync();
        var id = (await SaveAsync(car, _data.LocalAt(3, 10), _data.LocalAt(4, 10))).Value;

        _data.ActAsStaff(AppRoles.Reception);
        try
        {
            Assert.True((await Service().ListAsync(new MaintenanceFilterDto())).IsSuccess);
            Assert.True((await Service().GetAsync(id)).IsSuccess);
            Assert.False(Service().CanManage);
            Assert.Equal(CommonErrors.Forbidden, (await Service().SaveAsync(Form(car, _data.LocalAt(5, 10), null), true)).Errors.Single().Code);
            Assert.Equal(CommonErrors.Forbidden, (await Service().CloseAsync(id, await VersionAsync(id))).Errors.Single().Code);
            Assert.Equal(CommonErrors.Forbidden, (await Service().DeleteAsync(id)).Errors.Single().Code);
            Assert.Equal(CommonErrors.Forbidden, (await Service().UploadFileAsync(id, "a.pdf", new MemoryStream("%PDF-1.4 x"u8.ToArray()))).Errors.Single().Code);

            _data.ActAsStaff(AppRoles.Accountant);
            Assert.Equal(CommonErrors.Forbidden, (await Service().ListAsync(new MaintenanceFilterDto())).Errors.Single().Code);
            Assert.Equal(CommonErrors.Forbidden, (await Service().GetAsync(id)).Errors.Single().Code);
        }
        finally
        {
            _data.ActAsStaff(AppRoles.Operations);
        }
    }

    [Fact]
    public async Task List_files_delete_and_car_delete_rule()
    {
        var car = await _data.CarAsync();
        var open = (await SaveAsync(car, _data.LocalAt(-1, 10), null)).Value;
        var closed = (await SaveAsync(car, _data.LocalAt(-5, 10), _data.LocalAt(-4, 10))).Value;

        var file = await Service().UploadFileAsync(closed, "invoice.pdf", new MemoryStream("%PDF-1.4 x"u8.ToArray()));
        Assert.True(file.IsSuccess);
        Assert.Single((await Service().GetAsync(closed)).Value.Files);

        string plate;
        await using (var cars = await _data.DbAsync())
        {
            plate = await cars.Cars.Where(c => c.Id == car).Select(c => c.PlateNumber).SingleAsync();
        }

        var list = (await Service().ListAsync(new MaintenanceFilterDto { Search = plate })).Value;
        Assert.Equal(new[] { closed, open }, list.Items.Select(m => m.Id)); // newest record first
        Assert.Equal(new[] { open }, (await Service().ListAsync(new MaintenanceFilterDto { Search = plate, OpenOnly = true })).Value.Items.Select(m => m.Id));

        _data.ActAsStaff(AppRoles.Admin);
        Assert.Equal(FleetErrors.CarHasMaintenance, (await _core.CreateScope().ServiceProvider.GetRequiredService<FleetService>().DeleteCarAsync(car)).Errors.Single().Code);
        _data.ActAsStaff(AppRoles.Operations);

        Assert.True((await Service().DeleteAsync(closed)).IsSuccess);
        await using var db = await _data.DbAsync();
        var deleted = await db.MaintenanceRecords.IgnoreQueryFilters().SingleAsync(m => m.Id == closed);
        Assert.True(deleted.IsDeleted);
        Assert.True((await db.Attachments.IgnoreQueryFilters().SingleAsync(a => a.Id == file.Value.Id)).IsDeleted);
        Assert.Equal(AttachmentEntityTypes.Maintenance, (await db.Attachments.IgnoreQueryFilters().SingleAsync(a => a.Id == file.Value.Id)).EntityType);
    }

    private MaintenanceService Service() => _core.CreateScope().ServiceProvider.GetRequiredService<MaintenanceService>();

    private static MaintenanceEditDto Form(int carId, DateTime start, DateTime? end) => new()
    {
        CarId = carId,
        Type = MaintenanceType.Repair,
        StartLocal = start,
        EndLocal = end,
    };

    private Task<Result<int>> SaveAsync(int carId, DateTime start, DateTime? end, bool acceptOverlap = false) =>
        Service().SaveAsync(Form(carId, start, end), acceptOverlap);

    /// <summary>A staff booking (Operations books too, Instructions §5).</summary>
    private Task<Result<BookingCreatedDto>> CreateAsync(int carId, int customerId, DateTime pickup, DateTime ret, bool confirmNow = false) =>
        _data.Bookings().CreateAsync(new BookingRequestDto
        {
            CarId = carId,
            CustomerId = customerId,
            PickupLocal = pickup,
            ReturnLocal = ret,
            ConfirmNow = confirmNow,
        });

    private async Task<MaintenanceRecord> LoadAsync(int id)
    {
        await using var db = await _data.DbAsync();
        return await db.MaintenanceRecords.AsNoTracking().SingleAsync(m => m.Id == id);
    }

    private async Task<byte[]> VersionAsync(int id) => (await LoadAsync(id)).RowVersion;

    private async Task<List<Notification>> EmailsAsync(int recordId)
    {
        await using var db = await _data.DbAsync();
        return await db.Notifications.AsNoTracking()
            .Where(n => n.TemplateKey == NotificationTemplateKeys.MaintenanceOverlapsBookings
                && n.RelatedEntityType == nameof(MaintenanceRecord) && n.RelatedEntityId == recordId)
            .ToListAsync();
    }
}
