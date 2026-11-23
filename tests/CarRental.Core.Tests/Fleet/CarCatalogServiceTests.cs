using CarRental.Core.Fleet;
using CarRental.Core.Tests.Attachments;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Fleet;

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
        var all = await Catalog().ListAsync(null, 1);

        _core.CurrentUser.SetRoles(AppRoles.Operations); // staff lookup of the plates for the assertion
        var plates = await PlatesAsync(all.Items.Select(i => i.Id));
        Assert.Equal(["ECO 1", "ECO 2", "SUV 1"], plates.Order());
        var eco1 = all.Items.Single(i => i.Make == "Hyundai");
        Assert.Equal("اقتصادية", eco1.CategoryNameAr);
        Assert.Equal(1500, eco1.DepositAmount);
        Assert.NotNull(eco1.ThumbnailPath);
        Assert.Equal(all.Items.OrderBy(i => i.DailyPrice).Select(i => i.Id), all.Items.Select(i => i.Id));

        var categories = await Catalog().CategoriesAsync();
        Assert.Equal(2, categories.Single(c => c.NameEn == economy).CarCount);
        Assert.Equal(1, categories.Single(c => c.NameEn == suv).CarCount);
    }

    [Fact]
    public async Task Filter_by_category_english_name_and_paging()
    {
        var (economy, _) = await SeedAsync();

        var filtered = await Catalog().ListAsync(economy, 1);
        Assert.All(filtered.Items, i => Assert.Equal(economy, i.CategoryNameEn));
        Assert.Equal(2, filtered.TotalCount);

        Assert.Empty((await Catalog().ListAsync("No Such Category", 1)).Items);

        var page99 = await Catalog().ListAsync(economy, 99);
        Assert.Empty(page99.Items);
        Assert.Equal(CarCatalogService.PageSize, page99.PageSize);
    }

    private CarCatalogService Catalog() => _core.CreateScope().ServiceProvider.GetRequiredService<CarCatalogService>();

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
        if (existing.Any(c => c.NameEn == "Economy"))
        {
            return ("Economy", "SUV");
        }

        var economy = (await Fleet().SaveCategoryAsync(new CategoryEditDto { NameAr = "اقتصادية", NameEn = "Economy", DepositAmount = 1500 })).Value;
        var suv = (await Fleet().SaveCategoryAsync(new CategoryEditDto { NameAr = "دفع رباعي", NameEn = "SUV", DepositAmount = 5000 })).Value;

        var eco1 = await AddCarAsync(economy, "ECO 1", "Hyundai", 900);
        await Fleet().AddImageAsync(eco1, new MemoryStream(UploadRulesTests.Png));
        await AddCarAsync(economy, "ECO 2", "Kia", 950);
        await AddCarAsync(suv, "SUV 1", "Toyota", 2500);
        await AddCarAsync(suv, "SUV RETIRED", "Nissan", 2000, isActive: false);
        await AddCarAsync(economy, "ECO OOS", "Fiat", 800, status: CarStatus.OutOfService);

        return ("Economy", "SUV");
    }

    private async Task<int> AddCarAsync(int category, string plate, string make, decimal price, bool isActive = true, CarStatus status = CarStatus.Available) =>
        (await Fleet().SaveCarAsync(new CarEditDto
        {
            PlateNumber = plate,
            Make = make,
            Model = "Model",
            Year = 2023,
            CategoryId = category,
            DailyPrice = price,
            Status = status,
            IsActive = isActive,
        })).Value;
}
