using CarRental.Core.Fleet;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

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

    private async Task FeatureAsync(int carId, bool photo)
    {
        var db = await _app.DbAsync();
        var car = await db.Cars.SingleAsync(c => c.Id == carId);
        car.IsFeatured = true;
        if (photo)
        {
            db.CarImages.Add(new CarImage { CarId = carId, Path = $"cars/h{carId}.webp", ThumbnailPath = $"cars/h{carId}-t.webp", IsPrimary = true });
        }

        await db.SaveChangesAsync();
    }
}
