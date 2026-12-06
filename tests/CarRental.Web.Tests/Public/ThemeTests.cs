using System.Net;
using CarRental.Core.Settings;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Web.Tests.Public;

/// <summary>D62: the stylesheet built inside dotnet build is served; D63: every page carries the chosen theme's colours.</summary>
public class ThemeTests : IClassFixture<CarRentalWebFactory>
{
    private readonly CarRentalWebFactory _app;

    public ThemeTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task The_built_stylesheet_is_linked_and_served_without_bootstrap()
    {
        var browser = _app.CreateBrowser();
        var html = await browser.GetStringAsync("cars");

        Assert.Contains("css/app.", html);
        Assert.DoesNotContain("bootstrap", html, StringComparison.OrdinalIgnoreCase);

        using var css = await browser.GetAsync("css/app.css");
        Assert.Equal(HttpStatusCode.OK, css.StatusCode);
        var text = await css.Content.ReadAsStringAsync();
        Assert.Contains("tailwindcss v4.3", text);
        Assert.Contains("App Sans", text);
    }

    [Fact]
    public async Task Pages_carry_the_saved_theme_colours()
    {
        var browser = _app.CreateBrowser();
        var teal = BrandThemes.Get(BrandTheme.Teal);
        var burgundy = BrandThemes.Get(BrandTheme.Burgundy);

        Assert.Contains($"--color-primary:{teal.Primary};", await browser.GetStringAsync("cars"));

        try
        {
            await SetThemeAsync(BrandTheme.Burgundy);
            var html = await browser.GetStringAsync("Account/Login");
            Assert.Contains($"--color-primary:{burgundy.Primary};", html);
            Assert.Contains($"--color-sidebar:{burgundy.Sidebar};", html);
            Assert.DoesNotContain(teal.Primary, html);
        }
        finally
        {
            await SetThemeAsync(BrandTheme.Teal);
        }
    }

    private async Task SetThemeAsync(BrandTheme theme)
    {
        var db = await _app.DbAsync();
        await db.RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.BrandTheme, theme));
        await _app.Services.GetRequiredService<CachedRuntimeSettings>().ReloadAsync();
    }
}
