using CarRental.Core.Bookings;
using CarRental.Core.Fleet;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Fleet;

/// <summary>D64: the home page sections Featured, Lowest price and Most requested.</summary>
public class HomeCarsTests : IClassFixture<CoreServicesFixture>
{
    private readonly CoreServicesFixture _core;
    private readonly BookingTestData _data;

    public HomeCarsTests(CoreServicesFixture core)
    {
        _core = core;
        _data = new BookingTestData(core);
    }

    [Fact]
    public async Task Sections_show_only_visible_cars_with_a_photo()
    {
        await ClearCarsAsync();
        var shown = await CarAsync(500, featured: true);
        await CarAsync(400, featured: true, photo: false);                       // no photo
        await CarAsync(300, featured: true, isActive: false);                    // retired
        await CarAsync(200, featured: true, status: CarStatus.OutOfService);     // out of service
        var inMaintenance = await CarAsync(600, status: CarStatus.Maintenance);  // visible on /cars too (D32)
        await ConfirmedBookingsAsync(shown, 1);

        var home = await HomeAsync();

        Assert.Equal([shown], home.Featured.Select(c => c.Id));
        Assert.Equal([shown, inMaintenance], home.LowestPrice.Select(c => c.Id));
        Assert.Equal([shown], home.MostRequested.Select(c => c.Id));
        Assert.All(home.LowestPrice, c => Assert.NotNull(c.ThumbnailPath));
    }

    [Fact]
    public async Task Each_section_holds_at_most_six_cars_and_lowest_price_is_cheapest_first()
    {
        await ClearCarsAsync();
        var prices = new[] { 900m, 300m, 700m, 100m, 500m, 800m, 200m, 600m };
        var ids = new List<int>();
        foreach (var price in prices)
        {
            ids.Add(await CarAsync(price, featured: true));
        }

        var home = await HomeAsync();

        Assert.Equal(CarCatalogService.HomeSectionSize, home.Featured.Count);
        Assert.Equal([100m, 200m, 300m, 500m, 600m, 700m], home.LowestPrice.Select(c => c.DailyPrice));
        Assert.Empty(home.MostRequested); // no bookings yet: the section is hidden
    }

    [Fact]
    public async Task Most_requested_counts_bookings_confirmed_in_the_last_90_days()
    {
        await ClearCarsAsync();
        var popular = await CarAsync(1000);
        var second = await CarAsync(800);
        var old = await CarAsync(500);
        var pendingOnly = await CarAsync(400);
        var cheapTie = await CarAsync(300);

        await ConfirmedBookingsAsync(popular, 3);
        await ConfirmedBookingsAsync(second, 2, cancelledLater: true); // confirmed, then cancelled: still requested
        await ConfirmedBookingsAsync(cheapTie, 2);                     // same count as "second", cheaper first
        await ConfirmedBookingsAsync(old, 5, daysAgo: CarCatalogService.MostRequestedDays + 1);
        var customer = await _data.CustomerAsync();
        await _data.RawBookingAsync(pendingOnly, customer, _data.Clock.UtcNow.AddDays(5), _data.Clock.UtcNow.AddDays(6), BookingStatus.Pending);

        var home = await HomeAsync();

        Assert.Equal([popular, cheapTie, second], home.MostRequested.Select(c => c.Id));
    }

    [Fact]
    public async Task Hero_uses_the_first_featured_cars_photo_only_when_it_is_at_least_1200_px_wide()
    {
        await ClearCarsAsync();
        var first = await CarAsync(300, featured: true, width: CarCatalogService.HeroPhotoMinWidth);
        await CarAsync(200, width: 2400);                    // wider, but not featured
        await CarAsync(400, featured: true, width: 2400);   // featured, but not first

        var hero = await HeroAsync();

        Assert.Equal($"cars/{first}.webp", hero.ImagePath);
        Assert.Equal(first, hero.Car?.Id);
    }

    [Theory]
    [InlineData(CarCatalogService.HeroPhotoMinWidth - 1)]
    [InlineData(null)] // stored before sizes were recorded
    public async Task A_narrow_or_unknown_first_photo_gives_the_hero_without_a_photo_and_later_cars_are_not_tried(int? width)
    {
        await ClearCarsAsync();
        await CarAsync(300, featured: true, width: width);
        await CarAsync(400, featured: true, width: 2400);

        Assert.Equal(HomeHeroDto.None, await HeroAsync());
    }

    [Fact]
    public async Task No_featured_car_gives_the_hero_without_a_photo()
    {
        await ClearCarsAsync();
        await CarAsync(300, width: 2400);

        Assert.Equal(HomeHeroDto.None, await HeroAsync());
    }

    [Fact]
    public async Task The_hero_image_from_settings_wins_over_the_featured_car()
    {
        await ClearCarsAsync();
        await CarAsync(300, featured: true, width: 2400);
        await SetHeroImageAsync("public/hero.webp");
        try
        {
            Assert.Equal(new HomeHeroDto("public/hero.webp", null), await HeroAsync());
        }
        finally
        {
            await SetHeroImageAsync(null);
        }
    }

    private async Task<HomeHeroDto> HeroAsync() =>
        await _core.CreateScope().ServiceProvider.GetRequiredService<CarCatalogService>().HeroAsync();

    private async Task SetHeroImageAsync(string? path)
    {
        await using var db = await _core.CreateDbContextAsync();
        await db.RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.HeroImagePath, path));
        await _core.Services.GetRequiredService<CachedRuntimeSettings>().ReloadAsync();
    }

    private async Task<HomeCarsDto> HomeAsync() =>
        await _core.CreateScope().ServiceProvider.GetRequiredService<CarCatalogService>().HomeCarsAsync();

    private async Task<int> CarAsync(decimal price, bool featured = false, bool photo = true, bool isActive = true,
        CarStatus status = CarStatus.Available, int? width = null)
    {
        var id = await _data.CarAsync(price, isActive: isActive, status: status);
        await using var db = await _core.CreateDbContextAsync();
        var car = await db.Cars.SingleAsync(c => c.Id == id);
        car.IsFeatured = featured;
        if (photo)
        {
            db.CarImages.Add(new CarImage { CarId = id, Path = $"cars/{id}.webp", ThumbnailPath = $"cars/{id}-t.webp", IsPrimary = true, Width = width });
        }

        await db.SaveChangesAsync();
        return id;
    }

    private async Task ConfirmedBookingsAsync(int carId, int count, int daysAgo = 10, bool cancelledLater = false)
    {
        var customer = await _data.CustomerAsync();
        var confirmedAt = _data.Clock.UtcNow.AddDays(-daysAgo);
        for (var i = 0; i < count; i++)
        {
            var pickup = confirmedAt.AddDays(1 + (i * 3));
            await _data.RawBookingAsync(carId, customer, pickup, pickup.AddDays(1),
                cancelledLater ? BookingStatus.Cancelled : BookingStatus.Completed,
                change: b => b.ConfirmedAt = confirmedAt);
        }
    }

    // The tests in this class share one database: each starts from a fleet with no visible cars.
    private async Task ClearCarsAsync()
    {
        await using var db = await _core.CreateDbContextAsync();
        await db.Cars.ExecuteUpdateAsync(s => s.SetProperty(c => c.IsActive, false));
    }
}
