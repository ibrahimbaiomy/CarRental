using System.Net;
using System.Text.RegularExpressions;
using CarRental.Core.Alerts;
using CarRental.Core.Users;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static CarRental.Web.Tests.Infrastructure.HtmlForms;

namespace CarRental.Web.Tests.Alerts;

/// <summary>D72: the staff top bar shows the unread count; /admin/alerts lists the user's own alerts, staff only.</summary>
public class AlertPagesTests : IClassFixture<CarRentalWebFactory>
{
    private readonly CarRentalWebFactory _app;

    public AlertPagesTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task The_bell_shows_the_unread_count_and_the_list_shows_only_own_alerts()
    {
        var email = await _app.StaffAsync(AppRoles.Reception);
        var otherEmail = await _app.StaffAsync(AppRoles.Reception);
        await using (var db = await _app.DbAsync())
        {
            var me = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
            var other = await db.Users.Where(u => u.Email == otherEmail).Select(u => u.Id).SingleAsync();
            db.StaffAlerts.AddRange(
                new StaffAlert { UserId = me, Kind = StaffAlertKind.BookingCreated, Number = "BK-MINE-1", CustomerName = "Mona", CarLabel = "Kia Rio", Plate = "ب ه و 7034" },
                new StaffAlert { UserId = me, Kind = StaffAlertKind.BookingOverdue, Number = "BK-MINE-2", CustomerName = "Mona", CarLabel = "Kia Rio" },
                new StaffAlert { UserId = me, Kind = StaffAlertKind.BookingCreated, Number = "BK-MINE-READ", ReadAt = _app.Clock.UtcNow },
                new StaffAlert { UserId = other, Kind = StaffAlertKind.BookingCreated, Number = "BK-THEIRS" });
            await db.SaveChangesAsync();
        }

        var browser = _app.CreateBrowser();
        await SignInAsync(browser, email, CarRentalWebFactory.RenterPassword);

        var dashboard = await browser.GetStringAsync("admin");
        Assert.Contains("data-alert-bell", dashboard);
        Assert.Matches(new Regex("data-unread[^>]*>2<"), dashboard);
        Assert.Contains("BK-MINE-1", dashboard); // the dropdown's latest alerts
        Assert.DoesNotContain("BK-THEIRS", dashboard);

        var list = await browser.GetStringAsync("admin/alerts");
        Assert.Contains("BK-MINE-1", list);
        Assert.Contains("BK-MINE-READ", list);
        Assert.Contains("حجز جديد", list); // text from resources in the page language
        Assert.DoesNotContain("BK-THEIRS", list);
        Assert.DoesNotContain("href=\"admin/alerts?", list.Replace("admin/alerts?page", string.Empty, StringComparison.Ordinal)); // no ids in links (D48)
    }

    [Fact]
    public async Task The_alerts_page_is_for_staff_only()
    {
        var visitor = _app.CreateBrowser();
        var anonymous = await visitor.GetAsync("admin/alerts");
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        Assert.Contains("Account/Login", anonymous.Headers.Location!.OriginalString);

        var renter = _app.CreateBrowser();
        await SignInAsync(renter, (await _app.RenterAsync()).Email, CarRentalWebFactory.RenterPassword);
        var forbidden = await renter.GetAsync("admin/alerts");
        Assert.True(forbidden.StatusCode == HttpStatusCode.Forbidden
            || (forbidden.StatusCode == HttpStatusCode.Redirect && forbidden.Headers.Location!.OriginalString.Contains("AccessDenied", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Plates_are_one_unbroken_left_to_right_run_in_staff_lists()
    {
        var carId = await _app.CarAsync("Kia", "Rio", 900m);
        string plate;
        await using (var db = await _app.DbAsync())
        {
            plate = await db.Cars.Where(c => c.Id == carId).Select(c => c.PlateNumber).SingleAsync();
        }

        var browser = _app.CreateBrowser();
        await SignInAsync(browser, await _app.StaffAsync(AppRoles.Admin), CarRentalWebFactory.RenterPassword);
        var cars = await browser.GetStringAsync("admin/cars?size=100");
        Assert.Contains($"<bdi dir=\"ltr\" class=\"whitespace-nowrap \">{System.Net.WebUtility.HtmlEncode(plate)}</bdi>", cars);
    }
}
