using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Handovers;
using CarRental.Core.Maintenance;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Fleet;

// D32: the display status follows bookings, handovers and maintenance; OutOfService is kept.
public class CarStatusTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public CarStatusTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff(AppRoles.Operations);
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    [Theory]
    [InlineData(true, true, true, CarStatus.Rented)]
    [InlineData(false, true, true, CarStatus.Maintenance)]
    [InlineData(false, false, true, CarStatus.Booked)]
    [InlineData(false, false, false, CarStatus.Available)]
    public void Rented_wins_over_maintenance_over_booked(bool rented, bool maintenance, bool booked, CarStatus expected)
    {
        Assert.Equal(expected, CarStatusService.Derive(rented, maintenance, booked));
    }

    [Fact]
    public async Task Status_follows_confirm_pickup_return_and_repair()
    {
        var car = await _data.CarAsync();
        var customer = await _data.LicensedCustomerAsync();

        // Confirmed for a later day: still Available; a Confirmed pickup due now: Booked.
        await Create(car, customer, _data.LocalAt(5, 10), _data.LocalAt(6, 10), confirmNow: true);
        Assert.Equal(CarStatus.Available, await StatusAsync(car));
        var id = await _data.RawBookingAsync(car, customer, Now.AddHours(-1), Now.AddDays(1), BookingStatus.Pending);
        Assert.True((await _data.Bookings().ConfirmAsync(id, await _data.VersionAsync(id))).IsSuccess);
        Assert.Equal(CarStatus.Booked, await StatusAsync(car));

        Assert.True((await _data.Bookings().PickupAsync(id, new HandoverPickupDto(), await _data.VersionAsync(id))).IsSuccess);
        Assert.Equal(CarStatus.Rented, await StatusAsync(car));

        Assert.True((await _data.Bookings().ReturnAsync(id, new HandoverReturnDto { DamageNotes = "dent", NeedsRepair = true }, await _data.VersionAsync(id))).IsSuccess);
        Assert.Equal(CarStatus.Maintenance, await StatusAsync(car));

        var record = await RecordIdAsync(car);
        _core.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.True((await Maintenance().CloseAsync(record, await RecordVersionAsync(record))).IsSuccess);
        Assert.Equal(CarStatus.Available, await StatusAsync(car));
    }

    [Fact]
    public async Task Cancel_reassign_and_a_lapsed_deadline_update_the_status()
    {
        var customer = await _data.LicensedCustomerAsync();
        var first = await _data.CarAsync();
        var second = await _data.CarAsync();
        var id = await ConfirmedDueNowAsync(first, customer);
        Assert.Equal(CarStatus.Booked, await StatusAsync(first));

        Assert.True((await _data.Bookings().ReassignAsync(id, second, false, await _data.VersionAsync(id))).IsSuccess);
        Assert.Equal((CarStatus.Available, CarStatus.Booked), (await StatusAsync(first), await StatusAsync(second)));

        Assert.True((await _data.Bookings().CancelAsync(id, "changed plans", await _data.VersionAsync(id))).IsSuccess);
        Assert.Equal(CarStatus.Available, await StatusAsync(second));

        // A Confirmed booking past its payment deadline no longer holds the car (D51).
        var lapsedCar = await _data.CarAsync();
        await _data.RawBookingAsync(lapsedCar, customer, Now.AddHours(-1), Now.AddDays(1), BookingStatus.Confirmed, expiresAt: Now.AddMinutes(-1));
        await StatusService().RefreshAsync(lapsedCar);
        Assert.Equal(CarStatus.Available, await StatusAsync(lapsedCar));
    }

    [Fact]
    public async Task Planned_maintenance_shows_when_it_starts_and_the_worker_refresh_catches_up()
    {
        var car = await _data.CarAsync();
        var start = _data.Clock.ToLocal(Now.AddHours(2)).DateTime;
        Assert.True((await Maintenance().SaveAsync(new MaintenanceEditDto
        {
            CarId = car,
            Type = MaintenanceType.Service,
            StartLocal = new DateTime(start.Year, start.Month, start.Day, start.Hour, start.Minute, 0),
            EndLocal = start.AddHours(4),
        }, acceptOverlap: false)).IsSuccess);
        Assert.Equal(CarStatus.Available, await StatusAsync(car));

        _core.Time.Advance(TimeSpan.FromHours(3));
        Assert.True(await StatusService().RefreshAllAsync() >= 1);
        Assert.Equal(CarStatus.Maintenance, await StatusAsync(car));

        _core.Time.Advance(TimeSpan.FromHours(4)); // past the end (start + 4 h)
        await StatusService().RefreshAllAsync();
        Assert.Equal(CarStatus.Available, await StatusAsync(car));
    }

    [Fact]
    public async Task Out_of_service_is_kept_until_staff_set_the_car_available()
    {
        var car = await _data.CarAsync();
        var id = await ConfirmedDueNowAsync(car, await _data.LicensedCustomerAsync());
        Assert.True((await _data.Bookings().PickupAsync(id, new HandoverPickupDto(), await _data.VersionAsync(id))).IsSuccess);

        var fleet = _core.CreateScope().ServiceProvider.GetRequiredService<FleetService>();
        var form = (await fleet.GetCarAsync(car)).Value;
        form.Status = CarStatus.OutOfService;
        Assert.True((await fleet.SaveCarAsync(form)).IsSuccess);

        Assert.True((await _data.Bookings().ReturnAsync(id, new HandoverReturnDto(), await _data.VersionAsync(id))).IsSuccess);
        await StatusService().RefreshAllAsync();
        Assert.Equal(CarStatus.OutOfService, await StatusAsync(car));

        // Staff put it back: the status follows the car's bookings again (a booking due now: Booked).
        await ConfirmedDueNowAsync(car, await _data.LicensedCustomerAsync());
        form = (await fleet.GetCarAsync(car)).Value;
        form.Status = CarStatus.Available;
        Assert.True((await fleet.SaveCarAsync(form)).IsSuccess);
        Assert.Equal(CarStatus.Booked, await StatusAsync(car));
    }

    [Fact]
    public async Task A_cycle_without_a_status_change_leaves_the_car_row_untouched()
    {
        var car = await _data.CarAsync();
        await ConfirmedDueNowAsync(car, await _data.LicensedCustomerAsync());
        Assert.Equal(CarStatus.Booked, await StatusAsync(car));
        var before = await CarVersionAsync(car);

        await StatusService().RefreshAllAsync();
        await StatusService().RefreshAsync(car);

        Assert.Equal(before, await CarVersionAsync(car));
        Assert.Equal(CarStatus.Booked, await StatusAsync(car));
    }

    private async Task<byte[]> CarVersionAsync(int car)
    {
        await using var db = await _data.DbAsync();
        return await db.Cars.Where(c => c.Id == car).Select(c => c.RowVersion).SingleAsync();
    }

    private Task<Result<BookingCreatedDto>> Create(int car, int customer, DateTime pickup, DateTime ret, bool confirmNow) =>
        _data.Bookings().CreateAsync(new BookingRequestDto { CarId = car, CustomerId = customer, PickupLocal = pickup, ReturnLocal = ret, ConfirmNow = confirmNow });

    /// <summary>A Confirmed booking due an hour ago, with the car's status refreshed as a service would.</summary>
    private async Task<int> ConfirmedDueNowAsync(int car, int customer)
    {
        var id = await _data.RawBookingAsync(car, customer, Now.AddHours(-1), Now.AddDays(1), BookingStatus.Confirmed);
        await StatusService().RefreshAsync(car);
        return id;
    }

    private CarStatusService StatusService() => _core.CreateScope().ServiceProvider.GetRequiredService<CarStatusService>();

    private MaintenanceService Maintenance() => _core.CreateScope().ServiceProvider.GetRequiredService<MaintenanceService>();

    private async Task<CarStatus> StatusAsync(int car)
    {
        await using var db = await _data.DbAsync();
        return await db.Cars.Where(c => c.Id == car).Select(c => c.Status).SingleAsync();
    }

    private async Task<int> RecordIdAsync(int car)
    {
        await using var db = await _data.DbAsync();
        return await db.MaintenanceRecords.Where(m => m.CarId == car).Select(m => m.Id).SingleAsync();
    }

    private async Task<byte[]> RecordVersionAsync(int id)
    {
        await using var db = await _data.DbAsync();
        return await db.MaintenanceRecords.Where(m => m.Id == id).Select(m => m.RowVersion).SingleAsync();
    }
}
