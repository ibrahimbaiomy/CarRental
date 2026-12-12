using System.Net;
using CarRental.Core.Users;
using CarRental.Web.Tests.Infrastructure;
using static CarRental.Web.Tests.Infrastructure.HtmlForms;

namespace CarRental.Web.Tests.Admin;

/// <summary>Settings auto-save (F): no Save/Cancel buttons; options that would be invalid are off.</summary>
public class SettingsPageTests : IClassFixture<CarRentalWebFactory>
{
    private readonly CarRentalWebFactory _app;

    public SettingsPageTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task Settings_save_on_change_and_keep_invalid_options_off()
    {
        var browser = _app.CreateBrowser();
        await SignInAsync(browser, await _app.StaffAsync(AppRoles.Admin), CarRentalWebFactory.RenterPassword);

        var response = await browser.GetAsync("admin/settings");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("type=\"submit\"", html); // no Save button
        Assert.Contains("role=\"status\" aria-live=\"polite\"", html); // the save indicator
        Assert.Matches("class=\"pointer-events-none fixed end-4 top-20[^\"]*\" role=\"status\" aria-live=\"polite\"", html); // the toast region (top end corner, fixed, below the top bar in the staff area)
        Assert.Matches("<option value=\"Advance\" disabled", html); // the advance percent is 0 by default
        Assert.Matches("<option value=\"AutoOnPayment\" disabled", html); // no payment before confirmation by default (D23)
    }
}
