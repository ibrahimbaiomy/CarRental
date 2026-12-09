using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Users;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Web.Tests.Public;

/// <summary>
/// Greyed-out days in the range picker are only a help (D65): the server decides. Dates that cross an unavailable day
/// are sent straight to the services the screens call ("Send request" on /book, staff new booking, Extend), bypassing
/// the picker, as the signed-in user, through the app's own DI scope; each is refused under the D31 lock and overlap
/// check and nothing is created or changed.
/// </summary>
public class BookingServerCheckTests : IClassFixture<CarRentalWebFactory>
{
    private readonly CarRentalWebFactory _app;

    public BookingServerCheckTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task Dates_across_an_unavailable_day_are_refused_by_send_staff_create_and_extend_and_nothing_is_saved()
    {
        var car = await _app.CarAsync("Mk" + Guid.NewGuid().ToString("N")[..8], "Locked", 1000m);
        // Day 51 is wholly taken: unavailable (red) in the picker, so the picker would never offer this range.
        await _app.BusyAsync(car, _app.LocalAt(50, 10), _app.LocalAt(52, 10));
        var pickup = _app.LocalAt(48, 10);
        var crossing = _app.LocalAt(53, 10);

        var (renterEmail, customerId) = await _app.RenterAsync();
        var renterId = await UserIdAsync(renterEmail);
        var staffId = await UserIdAsync(await _app.StaffAsync(AppRoles.Reception));
        var (extendId, extendRowVersion, extendReturn) = await ConfirmedBookingAsync(car, customerId, _app.LocalAt(45, 10), _app.LocalAt(46, 10));
        var before = await BookingsOfCarAsync(car);

        // The renter's "Send request" (what BookingRequestForm sends), with dates the picker would not allow.
        var sent = await AsUserAsync(renterId, AppRoles.Customer, bookings => bookings.CreateAsync(new BookingRequestDto
        {
            CarId = car,
            PickupLocal = pickup,
            ReturnLocal = crossing,
        }));
        Assert.Equal(BookingErrors.CarNotAvailable, Assert.Single(sent.Errors).Code);

        // Staff new booking for the same dates.
        var created = await AsUserAsync(staffId, AppRoles.Reception, bookings => bookings.CreateAsync(new BookingRequestDto
        {
            CarId = car,
            CustomerId = customerId,
            PickupLocal = pickup,
            ReturnLocal = crossing,
        }));
        Assert.Equal(BookingErrors.CarNotAvailable, Assert.Single(created.Errors).Code);

        // Staff Extend of an earlier booking across the unavailable day.
        var extended = await AsUserAsync(staffId, AppRoles.Reception, bookings => bookings.ExtendAsync(extendId, crossing, extendRowVersion));
        Assert.Equal(BookingErrors.CarNotAvailable, Assert.Single(extended.Errors).Code);

        // Nothing was created and the extended booking still returns when it did.
        Assert.Equal(before, await BookingsOfCarAsync(car));
        await using var db = await _app.DbAsync();
        Assert.Equal(extendReturn, await db.Bookings.Where(b => b.Id == extendId).Select(b => b.ReturnDate).SingleAsync());
    }

    [Fact]
    public async Task A_past_pickup_a_pickup_inside_the_lead_time_and_a_too_short_rental_are_refused_and_nothing_is_saved()
    {
        var car = await _app.CarAsync("Mk" + Guid.NewGuid().ToString("N")[..8], "Past", 1000m);
        var (renterEmail, customerId) = await _app.RenterAsync();
        var renterId = await UserIdAsync(renterEmail);
        var staffId = await UserIdAsync(await _app.StaffAsync(AppRoles.Reception));
        int leadMinutes, minHours;
        await using (var db = await _app.DbAsync())
        {
            (leadMinutes, minHours) = await db.RentalSettings.Select(s => new ValueTuple<int, int>(s.MinLeadTimeMinutes, s.MinRentalHours)).SingleAsync();
        }

        var before = await BookingsOfCarAsync(car);
        var yesterday = _app.LocalAt(-1, 10);

        // A past pickup, as the picker would never send it: refused for the renter ("Send request") and for staff.
        var renterPast = await AsUserAsync(renterId, AppRoles.Customer, bookings => bookings.CreateAsync(new BookingRequestDto
        {
            CarId = car,
            PickupLocal = yesterday,
            ReturnLocal = yesterday.AddDays(3),
        }));
        Assert.Contains(renterPast.Errors, e => e.Code == BookingErrors.PickupInPast);

        var staffPast = await AsUserAsync(staffId, AppRoles.Reception, bookings => bookings.CreateAsync(new BookingRequestDto
        {
            CarId = car,
            CustomerId = customerId,
            PickupLocal = yesterday,
            ReturnLocal = yesterday.AddDays(3),
        }));
        Assert.Contains(staffPast.Errors, e => e.Code == BookingErrors.PickupInPast);

        // Inside the online lead time (renters only, D42): the first step after now, when the lead time is longer.
        if (leadMinutes > BookingRules.TimeStepMinutes)
        {
            var soon = NextStep(_app.Clock.ToLocal(_app.Clock.UtcNow).DateTime);
            var renterSoon = await AsUserAsync(renterId, AppRoles.Customer, bookings => bookings.CreateAsync(new BookingRequestDto
            {
                CarId = car,
                PickupLocal = soon,
                ReturnLocal = soon.AddDays(3),
            }));
            Assert.Contains(renterSoon.Errors, e => e.Code == BookingErrors.TooSoon);
        }

        // Shorter than MinRentalHours.
        var later = _app.LocalAt(20, 10);
        var tooShort = await AsUserAsync(renterId, AppRoles.Customer, bookings => bookings.CreateAsync(new BookingRequestDto
        {
            CarId = car,
            PickupLocal = later,
            ReturnLocal = later.AddHours(minHours).AddMinutes(-BookingRules.TimeStepMinutes),
        }));
        Assert.Contains(tooShort.Errors, e => e.Code == BookingErrors.TooShort);

        Assert.Equal(before, await BookingsOfCarAsync(car));
    }

    private static DateTime NextStep(DateTime local)
    {
        var step = BookingRules.TimeStepMinutes;
        var floored = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute / step * step, 0);
        return floored.AddMinutes(step);
    }

    /// <summary>Runs a call on the app's BookingService in its own scope, signed in as the user (as a circuit is).</summary>
    private async Task<T> AsUserAsync<T>(int userId, string role, Func<BookingService, Task<T>> call)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IActingUser>().ActAs(userId, [role]);
        return await call(scope.ServiceProvider.GetRequiredService<BookingService>());
    }

    private async Task<int> UserIdAsync(string email)
    {
        await using var db = await _app.DbAsync();
        return await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
    }

    private async Task<List<int>> BookingsOfCarAsync(int carId)
    {
        await using var db = await _app.DbAsync();
        return await db.Bookings.IgnoreQueryFilters().Where(b => b.CarId == carId).OrderBy(b => b.Id).Select(b => b.Id).ToListAsync();
    }

    private async Task<(int Id, byte[] RowVersion, DateTimeOffset Return)> ConfirmedBookingAsync(int carId, int customerId, DateTime pickupLocal, DateTime returnLocal)
    {
        await using var db = await _app.DbAsync();
        var booking = new Booking
        {
            Number = $"T-{Guid.NewGuid():N}"[..20],
            CarId = carId,
            CustomerId = customerId,
            PickupDate = _app.Utc(pickupLocal),
            ReturnDate = _app.Utc(returnLocal),
            Status = BookingStatus.Confirmed,
            RentalDays = 1,
            DailyPrice = 1000m,
        };
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return (booking.Id, booking.RowVersion, booking.ReturnDate);
    }
}
