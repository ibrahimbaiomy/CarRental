using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Bookings;

/// <summary>Staff list, details with allowed actions, and the free-car picker.</summary>
public class BookingQueryTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public BookingQueryTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    [Fact]
    public async Task List_searches_number_customer_and_plate_and_filters_status_and_local_pickup_days()
    {
        var car = await _data.CarAsync();
        var plate = await PlateAsync(car);
        var customer = await _data.CustomerAsync(name: "Search Target " + Guid.NewGuid().ToString("N")[..6]);
        var name = (await NameAsync(customer));
        var created = await _data.Bookings().CreateAsync(Request(car, customer, _data.LocalAt(3, 10), _data.LocalAt(4, 10)));
        var number = created.Value.Number;

        foreach (var term in new[] { number, name, plate })
        {
            var page = (await _data.Bookings().ListAsync(new BookingFilterDto { Search = term })).Value;
            Assert.Contains(page.Items, i => i.Number == number);
        }

        var byStatus = (await _data.Bookings().ListAsync(new BookingFilterDto { Search = number, Status = BookingStatus.Confirmed })).Value;
        Assert.Empty(byStatus.Items);

        var day = _data.Clock.Today.AddDays(3);
        Assert.Single((await _data.Bookings().ListAsync(new BookingFilterDto { Search = number, PickupFrom = day, PickupTo = day })).Value.Items);
        Assert.Empty((await _data.Bookings().ListAsync(new BookingFilterDto { Search = number, PickupFrom = day.AddDays(1) })).Value.Items);
        Assert.Empty((await _data.Bookings().ListAsync(new BookingFilterDto { Search = number, PickupTo = day.AddDays(-1) })).Value.Items);
    }

    [Fact]
    public async Task Details_show_actions_by_status_and_none_for_the_accountant()
    {
        var customer = await _data.LicensedCustomerAsync();
        var pending = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddDays(2), Now.AddDays(3), BookingStatus.Pending);
        var confirmedStarted = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddHours(-2), Now.AddDays(1), BookingStatus.Confirmed);
        var confirmedAhead = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddDays(2), Now.AddDays(3), BookingStatus.Confirmed);
        var pickedUp = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddDays(-1), Now.AddDays(1), BookingStatus.PickedUp);
        var expiredAhead = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddDays(2), Now.AddDays(3), BookingStatus.Expired);
        var lapsedPassed = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddHours(-1), Now.AddDays(1), BookingStatus.Pending, Now.AddMinutes(-5));
        var completed = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddDays(-3), Now.AddDays(-2), BookingStatus.Completed);

        Assert.Equal(new BookingActionsDto(true, true, false, false, true), await ActionsAsync(pending));
        Assert.Equal(new BookingActionsDto(false, true, true, true, true, Pickup: true), await ActionsAsync(confirmedStarted));
        Assert.Equal(new BookingActionsDto(false, true, false, true, true), await ActionsAsync(confirmedAhead));
        Assert.Equal(new BookingActionsDto(false, false, false, true, false, Return: true), await ActionsAsync(pickedUp));
        Assert.Equal(new BookingActionsDto(true, false, false, false, false), await ActionsAsync(expiredAhead));
        Assert.Equal(new BookingActionsDto(false, true, false, false, true), await ActionsAsync(lapsedPassed));
        Assert.Equal(BookingActionsDto.None, await ActionsAsync(completed));

        var details = (await _data.Bookings().GetAsync(lapsedPassed)).Value;
        Assert.True(details.IsLapsed);
        Assert.NotEmpty(details.RowVersion);

        _data.ActAsStaff(AppRoles.Accountant);
        Assert.Equal(BookingActionsDto.None, await ActionsAsync(pending));
        Assert.True((await _data.Bookings().ListAsync(new BookingFilterDto())).IsSuccess);

        var (_, userId) = await _data.RenterAsync();
        _data.ActAsRenter(userId);
        Assert.Equal(CommonErrors.Forbidden, (await _data.Bookings().GetAsync(pending)).Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden, (await _data.Bookings().ListAsync(new BookingFilterDto())).Errors.Single().Code);
    }

    [Fact]
    public async Task Free_car_picker_leaves_out_busy_inactive_and_out_of_service_cars_and_can_ignore_one_booking()
    {
        var customer = await _data.LicensedCustomerAsync();
        var free = await _data.CarAsync();
        var busy = await _data.CarAsync();
        var inTurnaround = await _data.CarAsync();
        var inactive = await _data.CarAsync(isActive: false);
        var outOfService = await _data.CarAsync(status: CarStatus.OutOfService);
        var pickup = _data.LocalAt(10, 10);
        var ret = _data.LocalAt(12, 10);
        var busyId = await _data.RawBookingAsync(busy, customer, _data.Utc(_data.LocalAt(11, 10)), _data.Utc(_data.LocalAt(13, 10)), BookingStatus.Confirmed);
        await _data.RawBookingAsync(inTurnaround, customer, _data.Utc(_data.LocalAt(12, 10, 30)), _data.Utc(_data.LocalAt(13, 10)), BookingStatus.Confirmed);

        var ids = (await _data.Bookings().AvailableCarsAsync(pickup, ret)).Value.Select(c => c.Id).ToList();

        Assert.Contains(free, ids);
        Assert.DoesNotContain(busy, ids);
        Assert.DoesNotContain(inTurnaround, ids);
        Assert.DoesNotContain(inactive, ids);
        Assert.DoesNotContain(outOfService, ids);

        // Reassigning the busy booking itself: its own car is not blocked by it.
        Assert.Contains(busy, (await _data.Bookings().AvailableCarsAsync(_data.LocalAt(11, 10), _data.LocalAt(13, 10), busyId)).Value.Select(c => c.Id));
        Assert.Equal(BookingErrors.ReturnNotAfterPickup, (await _data.Bookings().AvailableCarsAsync(ret, pickup)).Errors.Single().Code);
    }

    private async Task<BookingActionsDto> ActionsAsync(int bookingId) => (await _data.Bookings().GetAsync(bookingId)).Value.Actions;

    private async Task<string> PlateAsync(int carId)
    {
        await using var db = await _data.DbAsync();
        return await db.Cars.Where(c => c.Id == carId).Select(c => c.PlateNumber).SingleAsync();
    }

    private async Task<string> NameAsync(int customerId)
    {
        await using var db = await _data.DbAsync();
        return await db.Customers.Where(c => c.Id == customerId).Select(c => c.FullName).SingleAsync();
    }

    private static BookingRequestDto Request(int carId, int customerId, DateTime pickup, DateTime ret) => new()
    {
        CarId = carId,
        CustomerId = customerId,
        PickupLocal = pickup,
        ReturnLocal = ret,
    };
}
