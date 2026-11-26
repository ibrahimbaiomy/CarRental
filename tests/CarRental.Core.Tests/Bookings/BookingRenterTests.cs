using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Bookings;

/// <summary>Public search, the review before sending, and "my bookings" (D1, D14).</summary>
public class BookingRenterTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public BookingRenterTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    [Fact]
    public async Task Search_works_anonymously_lists_free_cars_with_totals_and_respects_the_category()
    {
        var category = await NewCategoryAsync();
        var free = await CarInAsync(category, 800m);
        var busy = await CarInAsync(category, 900m);
        await CarInAsync(category, 950m, CarStatus.OutOfService);
        await _data.RawBookingAsync(busy, await _data.CustomerAsync(), _data.Utc(_data.LocalAt(20, 10)), _data.Utc(_data.LocalAt(21, 10)), BookingStatus.Confirmed);

        _core.CurrentUser.UserId = null;
        _core.CurrentUser.SetRoles();
        var result = await _data.Bookings().SearchAsync(category, _data.LocalAt(20, 10), _data.LocalAt(22, 10), page: 1);

        Assert.True(result.IsSuccess, string.Join(",", result.Errors.Select(e => e.Code)));
        var offer = Assert.Single(result.Value.Items);
        Assert.Equal(free, offer.Car.Id);
        Assert.Equal(2, offer.RentalDays);
        Assert.Equal((1600m, 224m, 1824m), (offer.Subtotal, offer.TaxAmount, offer.TotalAmount)); // 14% tax
    }

    [Fact]
    public async Task Search_applies_the_online_limits()
    {
        var search = _data.Bookings();

        // The next 30-minute step after now is within the 120-minute online lead time.
        var localNow = _data.Clock.ToLocal(Now).DateTime;
        var soon = localNow.Date.AddMinutes((Math.Floor(localNow.TimeOfDay.TotalMinutes / 30) + 1) * 30);
        Assert.Contains((await search.SearchAsync(null, soon, soon.AddDays(2), 1)).Errors, e => e.Code == BookingErrors.TooSoon);
        Assert.Contains((await search.SearchAsync(null, _data.LocalAt(3, 10, 15), _data.LocalAt(4, 10), 1)).Errors, e => e.Code == BookingErrors.InvalidTimeStep);
        Assert.Contains((await search.SearchAsync(null, _data.LocalAt(4, 10), _data.LocalAt(3, 10), 1)).Errors, e => e.Code == BookingErrors.ReturnNotAfterPickup);
    }

    [Fact]
    public async Task Review_is_for_renters_and_shows_price_policy_and_license_status()
    {
        var car = await _data.CarAsync(dailyPrice: 1000m, deposit: 2500m);
        Assert.Equal(CommonErrors.Forbidden, (await _data.Bookings().ReviewAsync(car, _data.LocalAt(3, 10), _data.LocalAt(5, 10), false)).Errors.Single().Code);

        var (_, userId) = await _data.RenterAsync(); // a new renter has no license data yet
        _data.ActAsRenter(userId);
        var review = await _data.Bookings().ReviewAsync(car, _data.LocalAt(3, 10), _data.LocalAt(5, 10), withDriver: true);

        Assert.True(review.IsSuccess, string.Join(",", review.Errors.Select(e => e.Code)));
        var r = review.Value;
        Assert.Equal((2, 200m, 2400m, 336m, 2736m, 2500m),
            (r.Quote.RentalDays, r.Quote.DriverDailyFee, r.Quote.Subtotal, r.Quote.TaxAmount, r.Quote.TotalAmount, r.Quote.DepositAmount));
        Assert.Equal((10m, 48, true), (r.Policy.Value, r.Policy.FreeHours, r.Policy.Taxable));
        Assert.False(r.License.IsComplete);
        Assert.False(r.PaysOnlineBeforeConfirmation);
    }

    [Fact]
    public async Task Review_refuses_a_busy_or_hidden_car()
    {
        var (_, userId) = await _data.RenterAsync();
        var busy = await _data.CarAsync();
        await _data.RawBookingAsync(busy, await _data.CustomerAsync(), _data.Utc(_data.LocalAt(3, 10)), _data.Utc(_data.LocalAt(4, 10)), BookingStatus.Pending);
        var hidden = await _data.CarAsync(isActive: false);

        _data.ActAsRenter(userId);
        Assert.Equal(BookingErrors.CarNotAvailable, (await _data.Bookings().ReviewAsync(busy, _data.LocalAt(3, 12), _data.LocalAt(5, 10), false)).Errors.Single().Code);
        Assert.Equal(BookingErrors.CarNotBookable, (await _data.Bookings().ReviewAsync(hidden, _data.LocalAt(3, 12), _data.LocalAt(5, 10), false)).Errors.Single().Code);
    }

    [Fact]
    public async Task My_bookings_shows_only_own_bookings_with_cancel_allowed_per_D24()
    {
        var (customerId, userId) = await _data.RenterAsync();
        var (otherCustomer, _) = await _data.RenterAsync();
        var pending = await _data.RawBookingAsync(await _data.CarAsync(), customerId, Now.AddDays(3), Now.AddDays(4), BookingStatus.Pending);
        var confirmedAhead = await _data.RawBookingAsync(await _data.CarAsync(), customerId, Now.AddDays(2), Now.AddDays(3), BookingStatus.Confirmed);
        var confirmedStarted = await _data.RawBookingAsync(await _data.CarAsync(), customerId, Now.AddHours(-1), Now.AddDays(1), BookingStatus.Confirmed);
        var cancelled = await _data.RawBookingAsync(await _data.CarAsync(), customerId, Now.AddDays(5), Now.AddDays(6), BookingStatus.Cancelled,
            change: b => { b.CancellationFeeAmount = 100m; b.CancellationFeeTax = 14m; });
        var foreign = await _data.RawBookingAsync(await _data.CarAsync(), otherCustomer, Now.AddDays(3), Now.AddDays(4), BookingStatus.Pending);

        _data.ActAsRenter(userId);
        var mine = (await _data.Bookings().MyBookingsAsync()).Value;

        Assert.Equal(new[] { pending, confirmedAhead, confirmedStarted, cancelled }.Order(), mine.Select(b => b.Id).Order());
        Assert.DoesNotContain(mine, b => b.Id == foreign);
        Assert.True(mine.Single(b => b.Id == pending).CanCancel);
        Assert.True(mine.Single(b => b.Id == confirmedAhead).CanCancel);
        Assert.False(mine.Single(b => b.Id == confirmedStarted).CanCancel);
        Assert.False(mine.Single(b => b.Id == cancelled).CanCancel);
        Assert.Equal(114m, mine.Single(b => b.Id == cancelled).CancellationFeeTotal);
        Assert.NotEmpty(mine.Single(b => b.Id == pending).RowVersion);

        _data.ActAsStaff();
        Assert.Equal(CommonErrors.Forbidden, (await _data.Bookings().MyBookingsAsync()).Errors.Single().Code);
    }

    private async Task<string> NewCategoryAsync()
    {
        await using var db = await _data.DbAsync();
        var category = new CarCategory { NameAr = "فئة", NameEn = "Search", Slug = $"s-{Guid.NewGuid():N}"[..20], DepositAmount = 1000m };
        db.CarCategories.Add(category);
        await db.SaveChangesAsync();
        return category.Slug;
    }

    private async Task<int> CarInAsync(string slug, decimal price, CarStatus status = CarStatus.Available)
    {
        await using var db = await _data.DbAsync();
        var category = await db.CarCategories.SingleAsync(c => c.Slug == slug);
        var car = new Car { Make = "Kia", Model = "Rio", Year = 2023, CategoryId = category.Id, DailyPrice = price, IsActive = true, Status = status };
        car.SetPlate($"S {Guid.NewGuid():N}"[..18]);
        db.Cars.Add(car);
        await db.SaveChangesAsync();
        return car.Id;
    }
}
