using CarRental.Core.Bookings;
using CarRental.Core.Handovers;
using CarRental.Core.Tests.Infrastructure;

namespace CarRental.Core.Tests.Bookings;

/// <summary>
/// D16 + D26: with the driver service on, a renter whose licence would block the rental (incomplete, expiring
/// before the return, under age) gets a forced driver, and a booking with driver skips the licence and age rules at
/// confirm and pickup; the blacklist always applies. With the service off the licence rules block as before.
/// </summary>
public class DriverRuleTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public DriverRuleTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    [Fact]
    public async Task An_unlicensed_customer_gets_a_forced_driver_and_the_booking_confirms()
    {
        var car = await _data.CarAsync(1000m);
        var customer = await _data.CustomerAsync(); // no licence data

        var created = await _data.Bookings().CreateAsync(Request(car, customer, withDriver: false, confirmNow: true));

        Assert.True(created.IsSuccess, string.Join(", ", created.Errors.Select(e => e.Code)));
        var booking = await _data.LoadAsync(created.Value.Id);
        Assert.True(booking.WithDriver);
        Assert.Equal((200m, 1200m), (booking.DriverDailyFee, booking.Subtotal)); // 1 day: 1000 + driver 200
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
    }

    [Fact]
    public async Task A_licensed_customer_chooses_freely()
    {
        var car = await _data.CarAsync(1000m);
        var customer = await _data.LicensedCustomerAsync();

        var option = (await _data.Bookings().DriverOptionAsync(customer, _data.LocalAt(3, 10), _data.LocalAt(4, 10))).Value;
        var created = await _data.Bookings().CreateAsync(Request(car, customer, withDriver: false));

        Assert.Equal((true, false, 200m), (option.Offered, option.Forced, option.DailyFee));
        Assert.Empty(option.Reasons);
        Assert.False((await _data.LoadAsync(created.Value.Id)).WithDriver);
    }

    [Fact]
    public async Task A_licence_expiring_before_the_return_or_an_under_age_renter_also_forces_the_driver()
    {
        var expiring = await _data.LicensedCustomerAsync(change: c => c.LicenseExpiry = _data.Clock.Today.AddDays(3));
        var young = await _data.LicensedCustomerAsync(change: c => c.DateOfBirth = _data.Clock.Today.AddYears(-18));

        var beforeExpiry = (await _data.Bookings().DriverOptionAsync(expiring, _data.LocalAt(1, 10), _data.LocalAt(2, 10))).Value;
        var afterExpiry = (await _data.Bookings().DriverOptionAsync(expiring, _data.LocalAt(1, 10), _data.LocalAt(5, 10))).Value;
        var underAge = (await _data.Bookings().DriverOptionAsync(young, _data.LocalAt(1, 10), _data.LocalAt(2, 10))).Value;

        Assert.False(beforeExpiry.Forced);
        Assert.True(afterExpiry.Forced);
        Assert.Equal(BookingErrors.LicenseExpiresBeforeReturn, afterExpiry.Reasons.Single().Code);
        Assert.True(underAge.Forced);
        Assert.Equal(BookingErrors.UnderMinimumAge, underAge.Reasons.Single().Code);

        var car = await _data.CarAsync();
        var created = await _data.Bookings().CreateAsync(Request(car, expiring, withDriver: false, days: 4));
        Assert.True((await _data.LoadAsync(created.Value.Id)).WithDriver);
    }

    [Fact]
    public async Task With_the_service_off_nothing_is_forced_and_the_licence_blocks_confirmation()
    {
        await _data.UpdateSettingsAsync(s => s.DriverEnabled = false);
        try
        {
            var car = await _data.CarAsync();
            var customer = await _data.CustomerAsync();

            var option = (await _data.Bookings().DriverOptionAsync(customer, _data.LocalAt(3, 10), _data.LocalAt(4, 10))).Value;
            var created = await _data.Bookings().CreateAsync(Request(car, customer, withDriver: false));
            var booking = await _data.LoadAsync(created.Value.Id);
            var confirm = await _data.Bookings().ConfirmAsync(booking.Id, booking.RowVersion);

            Assert.Equal((false, false), (option.Offered, option.Forced));
            Assert.Equal(BookingErrors.LicenseIncomplete, option.Reasons.Single().Code);
            Assert.False(booking.WithDriver);
            Assert.Equal(BookingErrors.LicenseIncomplete, confirm.Errors.Single().Code);
        }
        finally
        {
            await _data.UpdateSettingsAsync(s => s.DriverEnabled = true);
        }
    }

    [Fact]
    public async Task A_booking_with_driver_skips_the_licence_at_confirm_and_pickup_but_not_the_blacklist()
    {
        var unlicensed = await _data.CustomerAsync();
        var pending = await _data.RawBookingAsync(await _data.CarAsync(), unlicensed, Now.AddDays(3), Now.AddDays(4), BookingStatus.Pending,
            change: b => b.WithDriver = true);
        var pickup = await _data.RawBookingAsync(await _data.CarAsync(), unlicensed, Now.AddHours(-1), Now.AddDays(1), BookingStatus.Confirmed,
            change: b => b.WithDriver = true);

        Assert.True((await _data.Bookings().ConfirmAsync(pending, await _data.VersionAsync(pending))).IsSuccess);
        Assert.True((await _data.Bookings().PickupAsync(pickup, new HandoverPickupDto { Odometer = 0 }, await _data.VersionAsync(pickup))).IsSuccess);

        var blacklisted = await _data.CustomerAsync();
        await using (var db = await _data.DbAsync())
        {
            (await db.Customers.FindAsync(blacklisted))!.IsBlacklisted = true;
            await db.SaveChangesAsync();
        }

        var refused = await _data.RawBookingAsync(await _data.CarAsync(), blacklisted, Now.AddDays(3), Now.AddDays(4), BookingStatus.Pending,
            change: b => b.WithDriver = true);
        Assert.Equal(BookingErrors.CustomerBlacklisted, (await _data.Bookings().ConfirmAsync(refused, await _data.VersionAsync(refused))).Errors.Single().Code);
    }

    [Fact]
    public async Task The_renter_review_shows_the_forced_driver_and_prices_it()
    {
        var (_, userId) = await _data.RenterAsync();
        var car = await _data.CarAsync(1000m);
        _data.ActAsRenter(userId);

        var review = (await _data.Bookings().ReviewAsync(car, _data.LocalAt(3, 10), _data.LocalAt(4, 10), withDriver: false)).Value;
        var noDates = (await _data.Bookings().ReviewAsync(car, null, null, withDriver: false)).Value;

        Assert.True(review.DriverForced);
        Assert.Equal(200m, review.Quote!.DriverDailyFee);
        Assert.True(noDates.DriverForced); // incomplete data blocks whatever the dates
    }

    private BookingRequestDto Request(int car, int customer, bool withDriver, bool confirmNow = false, int days = 1) => new()
    {
        CarId = car,
        CustomerId = customer,
        PickupLocal = _data.LocalAt(3, 10),
        ReturnLocal = _data.LocalAt(3 + days, 10),
        WithDriver = withDriver,
        ConfirmNow = confirmNow,
    };
}
