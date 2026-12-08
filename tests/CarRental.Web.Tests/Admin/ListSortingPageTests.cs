using System.Net;
using CarRental.Core.Customers;
using CarRental.Core.Users;
using CarRental.Web.Tests.Infrastructure;
using static CarRental.Web.Tests.Infrastructure.HtmlForms;

namespace CarRental.Web.Tests.Admin;

/// <summary>D69: a staff list renders the page, size and sort from the address, with sortable headers.</summary>
public class ListSortingPageTests : IClassFixture<CarRentalWebFactory>
{
    private readonly CarRentalWebFactory _app;

    public ListSortingPageTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task Customers_list_follows_the_sort_and_size_in_the_address()
    {
        await using (var db = await _app.DbAsync())
        {
            for (var i = 0; i < 12; i++)
            {
                db.Customers.Add(new Customer { FullName = $"Listcheck {i:00}", Phone = "0101" + Random.Shared.Next(1_000_000, 9_999_999) });
            }

            await db.SaveChangesAsync();
        }

        var browser = _app.CreateBrowser();
        await SignInAsync(browser, await _app.StaffAsync(AppRoles.Admin), CarRentalWebFactory.RenterPassword);

        var response = await browser.GetAsync("admin/customers?sort=name&dir=desc&size=25");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Contains("aria-sort=\"descending\"", html);
        Assert.Contains("aria-sort=\"none\"", html);
        Assert.Contains("<option value=\"25\" selected", html); // the page-size selector shows the size asked for

        var plain = await (await browser.GetAsync("admin/customers?sort=salary")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("aria-sort=\"descending\"", plain);
        Assert.DoesNotContain("aria-sort=\"ascending\"", plain); // unknown key: the default order, no column marked
    }
}
