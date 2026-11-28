using CarRental.Core.Demo;

namespace CarRental.Core.Tests.Demo;

public class DemoCarNamesTests
{
    [Theory]
    [InlineData("toyota-corolla", "Toyota", "Corolla", null)]
    [InlineData("ToyotaCorolla", "Toyota", "Corolla", null)]
    [InlineData("BMW_320i_2024", "BMW", "320i", 2024)]
    [InlineData("Hyundai_elantra_AD", "Hyundai", "Elantra AD", null)]
    [InlineData("Jetour_X90_plus_2026", "Jetour", "X90 Plus", 2026)]
    [InlineData("Mercedes_C200_AMG_2023", "Mercedes", "C200 AMG", 2023)]
    [InlineData("Opel_Grandland_2024", "Opel", "Grandland", 2024)]
    [InlineData("Opel_Grand_land_2024", "Opel", "Grand Land", 2024)]
    [InlineData("MG5", "MG", "5", null)]
    [InlineData("MG_HS_2025", "MG", "HS", 2025)]
    [InlineData("kia sportage 1985", "Kia", "Sportage 1985", null)]
    [InlineData("Peugeot_2008", "Peugeot", "2008", null)]
    public void The_folder_name_gives_make_model_and_year(string folder, string make, string model, int? year)
    {
        Assert.Equal(new DemoCarName(make, model, year), DemoCarNames.Parse(folder));
    }

    [Theory]
    [InlineData("Tesla")]
    [InlineData("  ")]
    public void A_folder_without_a_model_is_skipped(string folder)
    {
        Assert.Null(DemoCarNames.Parse(folder));
    }

    [Fact]
    public void Every_folder_in_seed_demo_photos_has_its_details_in_the_demo_catalog()
    {
        // Otherwise the car falls back to the default category, price and plate, without a color.
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "seed", "demo-photos"));
        Assert.True(Directory.Exists(root), root);
        foreach (var folder in Directory.GetDirectories(root).Select(Path.GetFileName))
        {
            var name = DemoCarNames.Parse(folder!);
            Assert.NotNull(name);
            var key = $"{name.Make} {name.Model}".ToLowerInvariant();
            Assert.True(DemoCatalog.Cars.Any(c => c.Key == key), $"{folder} → '{key}' is not in DemoCatalog.Cars");
        }
    }
}
