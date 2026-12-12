using CarRental.Core.Fleet;
using CarRental.Core.Settings;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Web.Tests.Public;

/// <summary>D64 and UI guidelines §10: the home page date search and its car sections.</summary>
public class HomePageTests : IClassFixture<CarRentalWebFactory>
{
    private readonly CarRentalWebFactory _app;

    public HomePageTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task Home_has_the_date_search_to_cars_and_shows_only_sections_with_cars()
    {
        var browser = _app.CreateBrowser();

        var before = await browser.GetStringAsync("");
        Assert.Contains("<form method=\"get\" action=\"cars\"", before); // plain GET to the cars page
        Assert.Contains("id=\"h-dates\"", before); // the range picker (D65) fills the hidden inputs
        Assert.Contains("type=\"hidden\" name=\"pickup\"", before);
        Assert.Contains("type=\"hidden\" name=\"return\"", before);
        Assert.DoesNotContain("datetime-local", before);
        Assert.DoesNotContain("data-home-section=\"home-featured\"", before);

        var make = $"Hm{Guid.NewGuid():N}"[..10];
        var featured = await _app.CarAsync(make, "Shown", 777m);
        var noPhoto = await _app.CarAsync(make, "NoPhoto", 1m);
        await FeatureAsync(featured, photo: true);
        await FeatureAsync(noPhoto, photo: false);

        var after = await browser.GetStringAsync("");
        Assert.Contains("data-home-section=\"home-featured\"", after);
        Assert.Contains("data-home-section=\"home-lowest\"", after);
        Assert.DoesNotContain("data-home-section=\"home-popular\"", after); // no confirmed bookings
        Assert.Contains($"data-car-title>{make} Shown ", after);
        Assert.DoesNotContain($"data-car-title>{make} NoPhoto ", after); // sections need a photo
        Assert.Matches("<a href=\"book/[a-z0-9-]+\"[^>]*data-car-title>" + make + " Shown ", after); // the whole card opens /book/{slug} (D48)
    }

    [Fact]
    public async Task Hero_shows_the_settings_image_or_a_wide_featured_photo_with_its_plate_tag_or_no_photo()
    {
        var browser = _app.CreateBrowser();
        var make = $"Hh{Guid.NewGuid():N}"[..10];
        var carId = await _app.CarAsync(make, "Hero", 0.10m); // cheapest: the first featured card
        await FeatureAsync(carId, photo: true, width: CarCatalogService.HeroPhotoMinWidth);
        var db = await _app.DbAsync();
        var slug = await db.Cars.Where(c => c.Id == carId).Select(c => c.Slug).SingleAsync();

        var wide = await browser.GetStringAsync("");
        Assert.Contains("data-hero=\"car\"", wide);
        Assert.Contains($"src=\"media/cars/h{carId}.webp\"", wide); // the large photo, not the thumbnail
        Assert.Matches($"<a href=\"book/{slug}\" data-hero-plate", wide);
        var plate = System.Text.RegularExpressions.Regex.Match(wide, "data-hero-plate[\\s\\S]*?</a>").Value;
        Assert.Contains($"{make} Hero", plate);
        Assert.Contains("0.10", plate); // the daily price

        await db.CarImages.Where(i => i.CarId == carId).ExecuteUpdateAsync(s => s.SetProperty(i => i.Width, CarCatalogService.HeroPhotoMinWidth - 1));
        var narrow = await browser.GetStringAsync("");
        Assert.Contains("data-hero=\"none\"", narrow);
        Assert.DoesNotContain("data-hero-plate", narrow);

        try
        {
            await SetHeroImageAsync("public/hero.webp");
            var image = await browser.GetStringAsync("");
            Assert.Contains("data-hero=\"image\"", image);
            Assert.Contains("src=\"media/public/hero.webp\"", image);
            Assert.DoesNotContain("data-hero-plate", image);
        }
        finally
        {
            await SetHeroImageAsync(null);
            await db.Cars.Where(c => c.Id == carId).ExecuteUpdateAsync(s => s.SetProperty(c => c.IsFeatured, false));
        }
    }

    private async Task SetHeroImageAsync(string? path)
    {
        var db = await _app.DbAsync();
        await db.RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.HeroImagePath, path));
        await _app.Services.GetRequiredService<CachedRuntimeSettings>().ReloadAsync();
    }

    private async Task FeatureAsync(int carId, bool photo, int? width = null)
    {
        var db = await _app.DbAsync();
        var car = await db.Cars.SingleAsync(c => c.Id == carId);
        car.IsFeatured = true;
        if (photo)
        {
            db.CarImages.Add(new CarImage { CarId = carId, Path = $"cars/h{carId}.webp", ThumbnailPath = $"cars/h{carId}-t.webp", IsPrimary = true, Width = width });
        }

        await db.SaveChangesAsync();
    }
}
