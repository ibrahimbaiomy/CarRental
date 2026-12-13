using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Bookings;

/// <summary>Public search with filters, the booking page (dates, busy periods, price), and "my bookings" (D1, D14).</summary>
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

        ActAsVisitor();
        var result = await _data.Bookings().SearchAsync(new CarSearchDto { Categories = [category], PickupLocal = _data.LocalAt(20, 10), ReturnLocal = _data.LocalAt(22, 10) });

        Assert.True(result.IsSuccess, string.Join(",", result.Errors.Select(e => e.Code)));
        var offer = Assert.Single(result.Value.Items);
        Assert.Equal(free, offer.Car.Id);
        Assert.Equal(2, offer.RentalDays);
        Assert.Equal((1600m, 224m, 1824m), (offer.Subtotal!.Value, offer.TaxAmount!.Value, offer.TotalAmount!.Value)); // 14% tax
    }

    [Fact]
    public async Task Search_without_dates_lists_every_visible_car_booked_or_not_with_the_daily_price_only()
    {
        var category = await NewCategoryAsync();
        var free = await CarInAsync(category, 800m);
        var booked = await CarInAsync(category, 900m);
        await CarInAsync(category, 950m, CarStatus.OutOfService);
        await CarInAsync(category, 700m, isActive: false);
        await _data.RawBookingAsync(booked, await _data.CustomerAsync(), Now.AddHours(-1), Now.AddDays(2), BookingStatus.PickedUp);

        ActAsVisitor();
        var page = (await _data.Bookings().SearchAsync(new CarSearchDto { Categories = [category] })).Value;

        Assert.Equal([free, booked], page.Items.Select(o => o.Car.Id)); // cheapest first
        Assert.All(page.Items, o => Assert.Null(o.TotalAmount));
        Assert.All(page.Items, o => Assert.Null(o.RentalDays));
    }

    [Fact]
    public async Task Search_filters_by_model_year_range_color_mileage_and_daily_price()
    {
        var make = NewMake();
        var a = await CarWithAsync(make, "Alpha", 2022, CarColor.White, 10_000, 700m);
        var b = await CarWithAsync(make, "Alpha", 2023, CarColor.Black, 40_000, 900m);
        var c = await CarWithAsync(make, "Beta", 2023, CarColor.White, 80_000, 1200m);
        var d = await CarWithAsync(make, "Beta", 2024, null, 5_000, 1500m);

        ActAsVisitor();
        async Task<int[]> Ids(CarSearchDto filter)
        {
            filter.Makes = [make];
            return await IdsAsync(filter);
        }

        Assert.Equal([a, b, c, d], await Ids(new CarSearchDto()));
        Assert.Equal([a, b], await Ids(new CarSearchDto { Models = ["Alpha"] }));
        Assert.Equal([a, b], await Ids(new CarSearchDto { Models = [" alpha "] })); // trimmed, case-insensitive
        Assert.Equal([a, c], await Ids(new CarSearchDto { Color = CarColor.White }));
        Assert.Equal([b, c], await Ids(new CarSearchDto { MileageFrom = 40_000 }));
        Assert.Equal([a, b, d], await Ids(new CarSearchDto { MileageTo = 40_000 }));
        Assert.Equal([b], await Ids(new CarSearchDto { MileageFrom = 20_000, MileageTo = 50_000 }));
        Assert.Equal([b, c], await Ids(new CarSearchDto { PriceFrom = 900m, PriceTo = 1200m }));
        Assert.Equal([c], await Ids(new CarSearchDto { Models = ["Beta"], YearFrom = 2023, YearTo = 2023, Color = CarColor.White, PriceTo = 1200m }));
        // "Gamma" is not a model of the selected make, so it is dropped (D64) and the make's cars show.
        Assert.Equal([a, b, c, d], await Ids(new CarSearchDto { Models = ["Gamma"] }));
        // With no make selected a model is kept as asked: an unknown one matches nothing.
        Assert.Empty(await IdsAsync(new CarSearchDto { Models = ["Gamma" + make] }));
    }

    [Fact]
    public async Task Search_year_range_is_inclusive_and_each_end_is_optional()
    {
        var make = NewMake();
        var y2020 = await CarWithAsync(make, "Alpha", 2020, null, 0, 500m);
        var y2022 = await CarWithAsync(make, "Alpha", 2022, null, 0, 600m);
        var y2024 = await CarWithAsync(make, "Alpha", 2024, null, 0, 700m);

        ActAsVisitor();
        Assert.Equal([y2022, y2024], await IdsAsync(new CarSearchDto { Makes = [make], YearFrom = 2022 }));
        Assert.Equal([y2020, y2022], await IdsAsync(new CarSearchDto { Makes = [make], YearTo = 2022 }));
        Assert.Equal([y2022], await IdsAsync(new CarSearchDto { Makes = [make], YearFrom = 2021, YearTo = 2023 }));
        Assert.Equal([y2020, y2022, y2024], await IdsAsync(new CarSearchDto { Makes = [make], YearFrom = 2020, YearTo = 2024 }));
        Assert.Empty(await IdsAsync(new CarSearchDto { Makes = [make], YearFrom = 2025 }));
        Assert.Empty(await IdsAsync(new CarSearchDto { Makes = [make], YearFrom = 2024, YearTo = 2020 })); // reversed range matches nothing
    }

    [Fact]
    public async Task Search_category_make_and_model_take_several_values()
    {
        var (toyota, kia, fiat) = (NewMake(), NewMake(), NewMake());
        var (cat1, cat2, cat3) = (await NewCategoryAsync(), await NewCategoryAsync(), await NewCategoryAsync());
        var corolla = await CarWithAsync(toyota, "Corolla", 2023, null, 0, 500m, cat1);
        var yaris = await CarWithAsync(toyota, "Yaris", 2023, null, 0, 600m, cat2);
        var rio = await CarWithAsync(kia, "Rio", 2023, null, 0, 700m, cat1);
        var tipo = await CarWithAsync(fiat, "Tipo", 2023, null, 0, 800m, cat3);

        ActAsVisitor();
        Assert.Equal([corolla, yaris, rio], await IdsAsync(new CarSearchDto { Makes = [toyota, kia] }));
        Assert.Equal([corolla, yaris, rio], await IdsAsync(new CarSearchDto { Makes = [toyota.ToLowerInvariant(), kia, kia, " "] }));
        Assert.Equal([corolla, rio, tipo], await IdsAsync(new CarSearchDto { Categories = [cat1, cat3] }));
        Assert.Equal([corolla, rio], await IdsAsync(new CarSearchDto { Categories = [cat1], Makes = [toyota, kia, fiat] }));
        Assert.Equal([yaris, rio], await IdsAsync(new CarSearchDto { Makes = [toyota, kia], Models = ["Yaris", "Rio"] }));
        Assert.Equal([corolla, tipo], await IdsAsync(new CarSearchDto { Categories = [cat1, cat3], Models = ["Corolla", "Tipo"] }));
    }

    [Fact]
    public async Task Search_drops_selected_models_that_do_not_belong_to_the_selected_makes()
    {
        var (toyota, kia) = (NewMake(), NewMake());
        var corolla = await CarWithAsync(toyota, "Corolla", 2023, null, 0, 500m);
        var yaris = await CarWithAsync(toyota, "Yaris", 2023, null, 0, 600m);
        var rio = await CarWithAsync(kia, "Rio", 2023, null, 0, 700m);

        ActAsVisitor();
        // Rio was picked while Kia was selected; Kia is now unticked: Rio is dropped, not matched.
        Assert.Equal([corolla, yaris], await IdsAsync(new CarSearchDto { Makes = [toyota], Models = ["Rio"] }));
        // A model that still matches stays.
        Assert.Equal([yaris], await IdsAsync(new CarSearchDto { Makes = [toyota], Models = ["Rio", "Yaris"] }));
        // With no make selected every model counts.
        Assert.Contains(rio, await IdsAsync(new CarSearchDto { Models = ["Rio"] }));
    }

    [Fact]
    public async Task Search_with_dates_combines_the_filters_with_availability()
    {
        var make = NewMake();
        var free = await CarWithAsync(make, "Alpha", 2023, CarColor.White, 10_000, 700m);
        var busy = await CarWithAsync(make, "Alpha", 2023, CarColor.White, 10_000, 800m);
        await CarWithAsync(make, "Alpha", 2023, CarColor.Black, 10_000, 900m);
        // Ends 30 minutes before the searched pickup: inside the 60-minute turnaround (D31), so still busy.
        await _data.RawBookingAsync(busy, await _data.CustomerAsync(), _data.Utc(_data.LocalAt(9, 10)), _data.Utc(_data.LocalAt(10, 9, 30)), BookingStatus.Pending);

        ActAsVisitor();
        var result = await _data.Bookings().SearchAsync(new CarSearchDto
        {
            Makes = [make],
            Color = CarColor.White,
            PickupLocal = _data.LocalAt(10, 10),
            ReturnLocal = _data.LocalAt(11, 10),
        });

        var offer = Assert.Single(result.Value.Items);
        Assert.Equal(free, offer.Car.Id);
        Assert.Equal((1, 798m), (offer.RentalDays!.Value, offer.TotalAmount!.Value));
    }

    [Fact]
    public async Task Search_applies_the_online_limits_and_needs_both_dates()
    {
        var search = _data.Bookings();
        CarSearchDto Dates(DateTime pickup, DateTime ret) => new() { PickupLocal = pickup, ReturnLocal = ret };

        // The next 30-minute step after now is within the 120-minute online lead time.
        var localNow = _data.Clock.ToLocal(Now).DateTime;
        var soon = localNow.Date.AddMinutes((Math.Floor(localNow.TimeOfDay.TotalMinutes / 30) + 1) * 30);
        Assert.Contains((await search.SearchAsync(Dates(soon, soon.AddDays(2)))).Errors, e => e.Code == BookingErrors.TooSoon);
        Assert.Contains((await search.SearchAsync(Dates(_data.LocalAt(3, 10, 15), _data.LocalAt(4, 10)))).Errors, e => e.Code == BookingErrors.InvalidTimeStep);
        Assert.Contains((await search.SearchAsync(Dates(_data.LocalAt(4, 10), _data.LocalAt(3, 10)))).Errors, e => e.Code == BookingErrors.ReturnNotAfterPickup);
        Assert.Contains((await search.SearchAsync(Dates(_data.LocalAt(3, 10), _data.LocalAt(3, 20)))).Errors, e => e.Code == BookingErrors.TooShort);
        Assert.Equal(BookingErrors.DatesIncomplete,
            (await search.SearchAsync(new CarSearchDto { PickupLocal = _data.LocalAt(3, 10) })).Errors.Single().Code);
        Assert.Equal(BookingErrors.DatesIncomplete,
            (await search.SearchAsync(new CarSearchDto { ReturnLocal = _data.LocalAt(3, 10) })).Errors.Single().Code);
    }

    [Fact]
    public async Task Review_is_open_to_visitors_and_shows_renters_their_price_policy_and_license_status()
    {
        var car = await _data.CarAsync(dailyPrice: 1000m, deposit: 2500m);

        // D67: a visitor sees the page and the price; no licence status and no forced driver (checked when a renter sends).
        _core.CurrentUser.UserId = null;
        _core.CurrentUser.SetRoles();
        var visitor = await _data.Bookings().ReviewAsync(car, _data.LocalAt(3, 10), _data.LocalAt(5, 10), withDriver: true);
        Assert.True(visitor.IsSuccess, string.Join(",", visitor.Errors.Select(e => e.Code)));
        Assert.Null(visitor.Value.License);
        Assert.False(visitor.Value.DriverForced);
        Assert.Equal(2736m, visitor.Value.Quote!.TotalAmount);

        var (_, userId) = await _data.RenterAsync(); // a new renter has no license data yet
        _data.ActAsRenter(userId);
        var review = await _data.Bookings().ReviewAsync(car, _data.LocalAt(3, 10), _data.LocalAt(5, 10), withDriver: true);

        Assert.True(review.IsSuccess, string.Join(",", review.Errors.Select(e => e.Code)));
        var r = review.Value;
        Assert.Empty(r.DateErrors);
        var quote = Assert.IsType<BookingQuoteDto>(r.Quote);
        Assert.Equal((2, 200m, 2400m, 336m, 2736m, 2500m),
            (quote.RentalDays, quote.DriverDailyFee, quote.Subtotal, quote.TaxAmount, quote.TotalAmount, quote.DepositAmount));
        Assert.Equal((10m, 48, true), (r.Policy.Value, r.Policy.FreeHours, r.Policy.Taxable));
        Assert.False(r.License!.IsComplete);
        Assert.False(r.PaysOnlineBeforeConfirmation);
    }

    [Fact]
    public async Task Review_without_dates_shows_the_car_and_no_price_yet()
    {
        var car = await _data.CarAsync(dailyPrice: 1000m);
        var (_, userId) = await _data.RenterAsync();
        _data.ActAsRenter(userId);

        var r = (await _data.Bookings().ReviewAsync(car, null, null, false)).Value;
        Assert.Equal(car, r.Car.Id);
        Assert.Null(r.Quote);
        Assert.Empty(r.DateErrors);

        var half = (await _data.Bookings().ReviewAsync(car, _data.LocalAt(3, 10), null, false)).Value;
        Assert.Null(half.Quote);
        Assert.Equal(BookingErrors.DatesIncomplete, half.DateErrors.Single().Code);
    }

    [Fact]
    public async Task Review_keeps_the_page_for_conflicting_or_invalid_dates_and_refuses_a_hidden_car()
    {
        var (_, userId) = await _data.RenterAsync();
        var busy = await _data.CarAsync();
        await _data.RawBookingAsync(busy, await _data.CustomerAsync(), _data.Utc(_data.LocalAt(3, 10)), _data.Utc(_data.LocalAt(4, 10)), BookingStatus.Pending);
        var hidden = await _data.CarAsync(isActive: false);
        var outOfService = await _data.CarAsync(status: CarStatus.OutOfService);

        _data.ActAsRenter(userId);
        var conflict = await _data.Bookings().ReviewAsync(busy, _data.LocalAt(3, 12), _data.LocalAt(5, 10), false);
        Assert.True(conflict.IsSuccess);
        Assert.Equal(BookingErrors.CarNotAvailable, conflict.Value.DateErrors.Single().Code);
        Assert.Null(conflict.Value.Quote);
        Assert.NotEmpty(conflict.Value.BusyPeriods);

        var tooShort = (await _data.Bookings().ReviewAsync(busy, _data.LocalAt(6, 10), _data.LocalAt(6, 12), false)).Value;
        Assert.Equal(BookingErrors.TooShort, tooShort.DateErrors.Single().Code);

        // Free right after the busy period plus the turnaround (D31).
        var after = (await _data.Bookings().ReviewAsync(busy, _data.LocalAt(4, 11), _data.LocalAt(5, 11), false)).Value;
        Assert.Empty(after.DateErrors);
        Assert.NotNull(after.Quote);

        Assert.Equal(BookingErrors.CarNotBookable, (await _data.Bookings().ReviewAsync(hidden, _data.LocalAt(3, 12), _data.LocalAt(5, 10), false)).Errors.Single().Code);
        Assert.Equal(BookingErrors.CarNotBookable, (await _data.Bookings().ReviewAsync(outOfService, null, null, false)).Errors.Single().Code);
    }

    [Fact]
    public async Task Review_lists_busy_periods_for_the_next_60_days_with_turnaround_merged_and_no_ended_holds()
    {
        var (_, userId) = await _data.RenterAsync();
        var car = await _data.CarAsync();
        var customer = await _data.CustomerAsync();
        // Overdue PickedUp booking: holds the car until now (D31), shown as now .. now + turnaround.
        await _data.RawBookingAsync(car, customer, Now.AddDays(-2), Now.AddHours(-3), BookingStatus.PickedUp);
        // Two bookings 30 minutes apart: with 60 minutes on each side they form one period.
        await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(3, 10)), _data.Utc(_data.LocalAt(4, 10)), BookingStatus.Confirmed);
        await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(4, 10, 30)), _data.Utc(_data.LocalAt(5, 10)), BookingStatus.Pending);
        // A separate period later on.
        await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(10, 8)), _data.Utc(_data.LocalAt(11, 18)), BookingStatus.Confirmed);
        // Not shown: cancelled, expired Pending (D44), beyond 60 days, another car.
        await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(20, 10)), _data.Utc(_data.LocalAt(21, 10)), BookingStatus.Cancelled);
        await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(25, 10)), _data.Utc(_data.LocalAt(26, 10)), BookingStatus.Pending, expiresAt: Now.AddMinutes(-1));
        await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(62, 10)), _data.Utc(_data.LocalAt(63, 10)), BookingStatus.Confirmed);
        await _data.RawBookingAsync(await _data.CarAsync(), customer, _data.Utc(_data.LocalAt(30, 10)), _data.Utc(_data.LocalAt(31, 10)), BookingStatus.Confirmed);

        _data.ActAsRenter(userId);
        var periods = (await _data.Bookings().ReviewAsync(car, null, null, false)).Value.BusyPeriods;

        var localNow = _data.Clock.ToLocal(Now).DateTime;
        Assert.Equal(
            [
                new BusyPeriodDto(localNow, localNow.AddHours(1)),
                new BusyPeriodDto(_data.LocalAt(3, 9), _data.LocalAt(5, 11)),
                new BusyPeriodDto(_data.LocalAt(10, 7), _data.LocalAt(11, 19)),
            ],
            periods);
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
        var mine = (await _data.Bookings().MyBookingsAsync()).Value.Items;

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

    private void ActAsVisitor()
    {
        _core.CurrentUser.UserId = null;
        _core.CurrentUser.SetRoles();
    }

    private async Task<string> NewCategoryAsync()
    {
        await using var db = await _data.DbAsync();
        var category = new CarCategory { NameAr = "فئة", NameEn = "Search", Slug = $"s-{Guid.NewGuid():N}"[..20], DepositAmount = 1000m };
        db.CarCategories.Add(category);
        await db.SaveChangesAsync();
        return category.Slug;
    }

    private async Task<int> CarInAsync(string slug, decimal price, CarStatus status = CarStatus.Available, bool isActive = true)
    {
        await using var db = await _data.DbAsync();
        var category = await db.CarCategories.SingleAsync(c => c.Slug == slug);
        var car = new Car { Make = "Kia", Model = "Rio", Year = 2023, CategoryId = category.Id, DailyPrice = price, IsActive = isActive, Status = status, Slug = $"s-{Guid.NewGuid():N}" };
        car.SetPlate($"S {Guid.NewGuid():N}"[..18]);
        db.Cars.Add(car);
        await db.SaveChangesAsync();
        return car.Id;
    }

    private static string NewMake() => "Mk" + Guid.NewGuid().ToString("N")[..8];

    private async Task<int[]> IdsAsync(CarSearchDto filter)
    {
        var result = await _data.Bookings().SearchAsync(filter);
        Assert.True(result.IsSuccess, string.Join(",", result.Errors.Select(e => e.Code)));
        return result.Value.Items.Select(o => o.Car.Id).ToArray();
    }

    private async Task<int> CarWithAsync(string make, string model, int year, CarColor? color, int mileage, decimal price, string? categorySlug = null)
    {
        await using var db = await _data.DbAsync();
        var category = categorySlug is null
            ? new CarCategory { NameAr = "فئة", NameEn = "Filter", Slug = $"f-{Guid.NewGuid():N}"[..20], DepositAmount = 0m }
            : await db.CarCategories.SingleAsync(c => c.Slug == categorySlug);
        var car = new Car
        {
            Make = make,
            Model = model,
            Year = year,
            Color = color,
            Mileage = mileage,
            Category = category,
            DailyPrice = price,
            IsActive = true,
            Status = CarStatus.Available,
            Slug = $"f-{Guid.NewGuid():N}",
        };
        car.SetPlate($"F {Guid.NewGuid():N}"[..18]);
        db.Cars.Add(car);
        await db.SaveChangesAsync();
        return car.Id;
    }
}
