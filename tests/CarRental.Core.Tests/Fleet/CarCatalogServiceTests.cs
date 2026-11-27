using CarRental.Core.Bookings;
using CarRental.Core.Fleet;
using CarRental.Core.Tests.Attachments;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Fleet;

/// <summary>The public listing (search without dates) and the filter dropdown values.</summary>
public class CarCatalogServiceTests : IClassFixture<CoreServicesFixture>
{
    private readonly CoreServicesFixture _core;

    public CarCatalogServiceTests(CoreServicesFixture core)
    {
        _core = core;
        _core.CurrentUser.UserId = 2;
        _core.CurrentUser.SetRoles(AppRoles.Operations);
    }

    [Fact]
    public async Task Public_listing_shows_active_in_service_cars_with_category_deposit_and_primary_thumbnail()
    {
        var (economy, suv) = await SeedAsync();

        _core.CurrentUser.UserId = null; // anonymous visitor
        _core.CurrentUser.SetRoles();
        var all = (await Search().SearchAsync(new CarSearchDto())).Value;

        _core.CurrentUser.SetRoles(AppRoles.Operations); // staff lookup of the plates for the assertion
        var plates = await PlatesAsync(all.Items.Select(i => i.Car.Id));
        Assert.Equal(["ECO 1", "ECO 2", "SUV 1"], plates.Order());
        var eco1 = all.Items.Single(i => i.Car.Make == "Hyundai").Car;
        Assert.Equal("اقتصادية", eco1.CategoryNameAr);
        Assert.Equal(1500, eco1.DepositAmount);
        Assert.Equal(("White", 12_000), (eco1.Color, eco1.Mileage));
        Assert.NotNull(eco1.ThumbnailPath);
        Assert.Equal(all.Items.OrderBy(i => i.Car.DailyPrice).Select(i => i.Car.Id), all.Items.Select(i => i.Car.Id));

        var categories = await Catalog().CategoriesAsync();
        Assert.Equal(2, categories.Single(c => c.Slug == economy).CarCount);
        Assert.Equal(1, categories.Single(c => c.Slug == suv).CarCount);
    }

    [Fact]
    public async Task Filter_by_category_slug_and_paging()
    {
        var (economy, _) = await SeedAsync();

        var filtered = (await Search().SearchAsync(new CarSearchDto { Category = economy })).Value;
        Assert.All(filtered.Items, i => Assert.Equal("Economy", i.Car.CategoryNameEn));
        Assert.Equal(2, filtered.TotalCount);

        Assert.Empty((await Search().SearchAsync(new CarSearchDto { Category = "no-such-category" })).Value.Items);

        var page99 = (await Search().SearchAsync(new CarSearchDto { Category = economy, Page = 99 })).Value;
        Assert.Empty(page99.Items);
        Assert.Equal(BookingService.SearchPageSize, page99.PageSize);
    }

    [Fact]
    public async Task Filter_options_come_from_visible_cars_only_and_models_follow_the_make()
    {
        await SeedAsync();

        var options = await Catalog().FilterOptionsAsync(null);
        Assert.Equal(["Hyundai", "Kia", "Toyota"], options.Makes); // not the retired Nissan or the out-of-service Fiat
        Assert.Equal(["Accent", "Land Cruiser", "Rio"], options.Models);
        Assert.Equal(["Black", "White"], options.Colors); // a car without a color adds nothing
        Assert.Equal(["Economy", "SUV"], options.Categories.Select(c => c.NameEn));

        Assert.Equal(["Rio"], (await Catalog().FilterOptionsAsync("Kia")).Models);
        Assert.Empty((await Catalog().FilterOptionsAsync("Fiat")).Models);
    }

    private CarCatalogService Catalog() => _core.CreateScope().ServiceProvider.GetRequiredService<CarCatalogService>();

    private BookingService Search() => _core.CreateScope().ServiceProvider.GetRequiredService<BookingService>();

    private FleetService Fleet() => _core.CreateScope().ServiceProvider.GetRequiredService<FleetService>();

    private async Task<List<string>> PlatesAsync(IEnumerable<int> ids)
    {
        var plates = new List<string>();
        foreach (var id in ids)
        {
            plates.Add((await Fleet().GetCarAsync(id)).Value.PlateNumber);
        }

        return plates;
    }

    /// <summary>Two categories: 2 visible economy cars, 1 visible SUV, plus one retired and one out-of-service car.</summary>
    private async Task<(string Economy, string Suv)> SeedAsync()
    {
        _core.CurrentUser.UserId = 2;
        _core.CurrentUser.SetRoles(AppRoles.Operations);

        // This class shares one database: reuse the seed if it already ran.
        var existing = await Catalog().CategoriesAsync();
        if (existing.Any(c => c.Slug == "economy"))
        {
            return ("economy", "suv");
        }

        var economy = (await Fleet().SaveCategoryAsync(new CategoryEditDto { NameAr = "اقتصادية", NameEn = "Economy", DepositAmount = 1500 })).Value;
        var suv = (await Fleet().SaveCategoryAsync(new CategoryEditDto { NameAr = "دفع رباعي", NameEn = "SUV", DepositAmount = 5000 })).Value;

        var eco1 = await AddCarAsync(economy, "ECO 1", "Hyundai", "Accent", "White", 900);
        await Fleet().AddImageAsync(eco1, new MemoryStream(UploadRulesTests.Png));
        await AddCarAsync(economy, "ECO 2", "Kia", "Rio", "Black", 950);
        await AddCarAsync(suv, "SUV 1", "Toyota", "Land Cruiser", null, 2500);
        await AddCarAsync(suv, "SUV RETIRED", "Nissan", "Patrol", "Red", 2000, isActive: false);
        await AddCarAsync(economy, "ECO OOS", "Fiat", "Tipo", "Blue", 800, status: CarStatus.OutOfService);

        return ("economy", "suv");
    }

    private async Task<int> AddCarAsync(int category, string plate, string make, string model, string? color, decimal price,
        bool isActive = true, CarStatus status = CarStatus.Available) =>
        (await Fleet().SaveCarAsync(new CarEditDto
        {
            PlateNumber = plate,
            Make = make,
            Model = model,
            Year = 2023,
            Color = color,
            Mileage = 12_000,
            CategoryId = category,
            DailyPrice = price,
            Status = status,
            IsActive = isActive,
        })).Value;
}
