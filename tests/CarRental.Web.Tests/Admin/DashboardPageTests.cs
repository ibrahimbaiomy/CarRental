using System.Net;
using CarRental.Core.Users;
using CarRental.Web.Tests.Infrastructure;
using static CarRental.Web.Tests.Infrastructure.HtmlForms;

namespace CarRental.Web.Tests.Admin;

/// <summary>The staff dashboard renders per role through the real app; the revenue chart only for money roles.</summary>
public class DashboardPageTests : IClassFixture<CarRentalWebFactory>
{
    private readonly CarRentalWebFactory _app;

    public DashboardPageTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Theory]
    [InlineData(AppRoles.Admin, true, true)]
    [InlineData(AppRoles.Accountant, true, false)]
    [InlineData(AppRoles.Reception, false, true)]
    public async Task Dashboard_shows_the_sections_of_the_role(string role, bool chart, bool fleet)
    {
        var browser = _app.CreateBrowser();
        await SignInAsync(browser, await _app.StaffAsync(role), CarRentalWebFactory.RenterPassword);

        var response = await browser.GetAsync("admin");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(chart, html.Contains("class=\"revenue-chart-svg\"", StringComparison.Ordinal));
        Assert.Equal(fleet, html.Contains("data-status=\"OutOfService\"", StringComparison.Ordinal)); // the fleet card lists every status, OutOfService included
        Assert.DoesNotContain("Admin_Placeholder", html);
    }
}
