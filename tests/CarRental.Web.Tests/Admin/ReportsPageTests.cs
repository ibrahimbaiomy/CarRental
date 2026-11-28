using System.Net;
using System.Text;
using CarRental.Core.Bookings;
using CarRental.Core.Customers;
using CarRental.Core.Users;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.AspNetCore.Localization;
using static CarRental.Web.Tests.Infrastructure.HtmlForms;

namespace CarRental.Web.Tests.Admin;

/// <summary>
/// The reports page reads its report and days from the query string (no ids, D48), and the CSV export
/// (a Controller, D5) gives every row of those filters with the page's role checks, UTF-8 with a BOM,
/// headers in the page language and Western digits (D60).
/// </summary>
public class ReportsPageTests : IClassFixture<CarRentalWebFactory>
{
    private readonly CarRentalWebFactory _app;

    public ReportsPageTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task The_page_keeps_report_and_days_from_the_query_string_and_shows_only_the_role_reports()
    {
        var admin = await BrowserAsync(AppRoles.Admin);
        var html = await admin.GetStringAsync("admin/reports?report=Revenue&from=2026-03-01&to=2026-03-31");
        Assert.Equal("2026-03-01", DateValue(html, "rp-from"));
        Assert.Equal("2026-03-31", DateValue(html, "rp-to"));
        Assert.Contains("class=\"revenue-chart-svg\"", html);
        Assert.Contains("href=\"reports/export?report=revenue&amp;from=2026-03-01&amp;to=2026-03-31\"", html);
        Assert.Contains("admin/reports?report=utilization&amp;from=2026-03-01&amp;to=2026-03-31", html); // tabs keep the days

        // The chart runs with the reading direction: the first day sits on the right in Arabic, on the left in English.
        Assert.True(FirstDayLabelX(html) > 400, "Arabic: first day on the right");
        var request = new HttpRequestMessage(HttpMethod.Get, "admin/reports?report=revenue&from=2026-03-01&to=2026-03-31");
        request.Headers.Add("Cookie", $"{CookieRequestCultureProvider.DefaultCookieName}={Uri.EscapeDataString(CookieRequestCultureProvider.MakeCookieValue(new RequestCulture("en-US")))}");
        var english = await (await admin.SendAsync(request)).Content.ReadAsStringAsync();
        Assert.True(FirstDayLabelX(english) < 80, "English: first day on the left");

        // Reception: only the bookings report; asking for revenue opens bookings.
        var reception = await BrowserAsync(AppRoles.Reception);
        var asked = await reception.GetStringAsync("admin/reports?report=revenue&from=2026-03-01&to=2026-03-31");
        Assert.DoesNotContain("class=\"revenue-chart-svg\"", asked);
        Assert.Contains("reports/export?report=bookings", asked);
        Assert.DoesNotContain("href=\"admin/reports?report=revenue", asked); // no revenue tab (the language switcher keeps the asked URL)

        // A reversed range shows the error and no export link.
        var reversed = await admin.GetStringAsync("admin/reports?report=bookings&from=2026-03-31&to=2026-03-01");
        Assert.DoesNotContain("reports/export?", reversed);
    }

    [Fact]
    public async Task Export_gives_every_row_as_utf8_csv_with_a_bom_and_headers_in_the_page_language()
    {
        var day = _app.Clock.Today.AddDays(150);
        var customer = await CustomerAsync("=HYPERLINK(\"x\")");
        var car = await _app.CarAsync("Kia", "Rio", 800m);
        for (var i = 0; i < 55; i++)
        {
            await BookingAsync(car, customer, _app.Utc(day.ToDateTime(new TimeOnly(10, 0))).AddMinutes(i), 1234.5m);
        }

        var url = $"reports/export?report=bookings&from={day:yyyy-MM-dd}&to={day:yyyy-MM-dd}";
        var staff = await BrowserAsync(AppRoles.Reception);
        var response = await staff.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"bookings-{day:yyyy-MM-dd}-{day:yyyy-MM-dd}.csv", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        var lines = Encoding.UTF8.GetString(bytes[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(56, lines.Length); // header + every row, not one page of 50
        Assert.StartsWith("\"الحجز\",\"الحالة\"", lines[0]); // Arabic headers (default language)
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\"", lines[1]); // a formula is never run by the spreadsheet
        Assert.Contains(",1234.50,", lines[1]); // decimal point, no grouping, Western digits
        Assert.Contains($",{day:yyyy-MM-dd} 10:00,", lines[1]);
        Assert.Contains("\"مؤكد\"", lines[1]);

        // English page language: English headers.
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Cookie", $"{CookieRequestCultureProvider.DefaultCookieName}={Uri.EscapeDataString(CookieRequestCultureProvider.MakeCookieValue(new RequestCulture("en-US")))}");
        var english = await staff.SendAsync(request);
        var text = Encoding.UTF8.GetString((await english.Content.ReadAsByteArrayAsync())[3..]);
        Assert.StartsWith("\"Booking\",\"Status\",\"Source\"", text);
        Assert.Contains("\"Confirmed\"", text);
    }

    [Fact]
    public async Task Export_runs_the_role_and_range_checks_of_the_page()
    {
        var reception = await BrowserAsync(AppRoles.Reception);
        var forbidden = await reception.GetAsync("reports/export?report=revenue&from=2026-01-01&to=2026-01-31");
        Assert.True(forbidden.StatusCode is HttpStatusCode.Forbidden
            || (forbidden.StatusCode == HttpStatusCode.Redirect && forbidden.Headers.Location!.OriginalString.Contains("AccessDenied", StringComparison.Ordinal)),
            forbidden.StatusCode.ToString());

        var accountant = await BrowserAsync(AppRoles.Accountant);
        Assert.Equal(HttpStatusCode.OK, (await accountant.GetAsync("reports/export?report=Revenue&from=2026-01-01&to=2026-01-31")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.GetAsync("reports/export?report=revenue&from=2026-01-31&to=2026-01-01")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.GetAsync("reports/export?report=revenue&from=2026-01-01&to=2027-01-03")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await accountant.GetAsync("reports/export?report=salaries")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await accountant.GetAsync("reports/export?report=1")).StatusCode);

        var visitor = _app.CreateBrowser();
        var anonymous = await visitor.GetAsync("reports/export?report=bookings");
        Assert.NotEqual(HttpStatusCode.OK, anonymous.StatusCode);
    }

    private async Task<HttpClient> BrowserAsync(string role)
    {
        var browser = _app.CreateBrowser();
        await SignInAsync(browser, await _app.StaffAsync(role), CarRentalWebFactory.RenterPassword);
        return browser;
    }

    private async Task<int> CustomerAsync(string name)
    {
        await using var db = await _app.DbAsync();
        var customer = new Customer { FullName = name, Phone = "0100" + Random.Shared.Next(1_000_000, 9_999_999) };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    private async Task BookingAsync(int car, int customer, DateTimeOffset pickup, decimal total)
    {
        await using var db = await _app.DbAsync();
        db.Bookings.Add(new Booking
        {
            Number = $"T-{Guid.NewGuid():N}"[..20],
            CarId = car,
            CustomerId = customer,
            PickupDate = pickup,
            ReturnDate = pickup.AddDays(1),
            Status = BookingStatus.Confirmed,
            RentalDays = 1,
            TotalAmount = total,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>x of the first day label of the chart (the only label anchored at "start").</summary>
    private static double FirstDayLabelX(string html)
    {
        var at = html.IndexOf("text-anchor=\"start\"", StringComparison.Ordinal);
        Assert.True(at >= 0);
        var tag = html[html.LastIndexOf("<text", at, StringComparison.Ordinal)..at];
        var x = tag.IndexOf("x=\"", StringComparison.Ordinal) + 3;
        return double.Parse(tag[x..tag.IndexOf('"', x)], System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The value of the date input with the given id.</summary>
    private static string? DateValue(string html, string id)
    {
        var at = html.IndexOf($"id=\"{id}\"", StringComparison.Ordinal);
        Assert.True(at >= 0, id);
        var tag = html[html.LastIndexOf('<', at)..html.IndexOf('>', at)];
        var value = tag.IndexOf("value=\"", StringComparison.Ordinal);
        return value < 0 ? null : tag[(value + 7)..tag.IndexOf('"', value + 7)];
    }
}
