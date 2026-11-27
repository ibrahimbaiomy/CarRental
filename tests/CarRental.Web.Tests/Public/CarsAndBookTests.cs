using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using CarRental.Core.Bookings;
using CarRental.Web.Infrastructure.Bookings;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using static CarRental.Web.Tests.Infrastructure.HtmlForms;

namespace CarRental.Web.Tests.Public;

/// <summary>
/// The public /cars search (GET form, filters in the query string, D1) and its "Book" POST to /book
/// (carId in the body, D48), through the real app. Pages render in Arabic, the default language.
/// </summary>
public class CarsAndBookTests : IClassFixture<CarRentalWebFactory>
{
    private static readonly CultureInfo Arabic = new("ar-EG");
    private readonly CarRentalWebFactory _app;

    public CarsAndBookTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task Cars_lists_every_visible_car_and_applies_the_query_string_filters()
    {
        var make = NewMake();
        await _app.CarAsync(make, "Alpha", 700m, "White", 2022);
        var black = await _app.CarAsync(make, "Beta", 900m, "Black", 2024);
        await _app.BusyAsync(black, _app.LocalAt(5, 10), _app.LocalAt(6, 10)); // booked, still listed without dates

        var browser = _app.CreateBrowser();
        var all = await browser.GetStringAsync($"cars?make={make}");
        Assert.Contains("Alpha", all);
        Assert.Contains("Beta", all);
        Assert.Contains($"<option value=\"{make}\" selected", all); // make dropdown built from the cars
        Assert.Contains("Account/Login?ReturnUrl=", all); // visitors sign in to book
        Assert.DoesNotContain("name=\"b.CarId\"", all);

        Assert.Equal(["Alpha"], Models(await browser.GetStringAsync($"cars?make={make}&color=White")));
        Assert.Equal(["Beta"], Models(await browser.GetStringAsync($"cars?make={make}&year=2024")));
        Assert.Equal(["Beta"], Models(await browser.GetStringAsync($"cars?make={make}&priceFrom=800&priceTo=1000")));
        Assert.Equal(["Alpha", "Beta"], Models(await browser.GetStringAsync($"cars?make={make}&mileageFrom=10000&mileageTo=30000")));
        Assert.Empty(Models(await browser.GetStringAsync($"cars?make={make}&mileageFrom=30000")));
        Assert.Equal(["Alpha"], Models(await browser.GetStringAsync($"cars?make={make}&model=Alpha")));
        Assert.Equal(["Alpha", "Beta"], Models(await browser.GetStringAsync($"cars?make={make}&year=not-a-number"))); // unreadable = not set
    }

    [Fact]
    public async Task Cars_with_dates_shows_only_free_cars_with_the_total_and_one_date_alone_is_refused()
    {
        var make = NewMake();
        await _app.CarAsync(make, "Free", 1000m);
        var busy = await _app.CarAsync(make, "Busy", 1000m);
        await _app.BusyAsync(busy, _app.LocalAt(10, 10), _app.LocalAt(11, 10));

        var browser = _app.CreateBrowser();
        var page = await browser.GetStringAsync($"cars?make={make}&pickup={Param(_app.LocalAt(10, 12))}&return={Param(_app.LocalAt(12, 12))}");
        Assert.Equal(["Free"], Models(page));
        Assert.Contains(Money(2000m), page); // 2 days x 1000 (default settings: no tax)

        var half = await browser.GetStringAsync($"cars?make={make}&pickup={Param(_app.LocalAt(10, 12))}");
        Assert.Contains(Text("Error.Bookings.DatesIncomplete"), half);
        Assert.Empty(Models(half));
    }

    [Fact]
    public async Task Book_from_cars_with_dates_carries_them_over_with_the_price_and_busy_periods()
    {
        var make = NewMake();
        var car = await _app.CarAsync(make, "Carry", 1000m);
        await _app.BusyAsync(car, _app.LocalAt(20, 10), _app.LocalAt(21, 10));
        var browser = await SignedInRenterAsync();
        var pickup = Param(_app.LocalAt(10, 10));
        var ret = Param(_app.LocalAt(13, 10));

        var cars = await browser.GetStringAsync($"cars?make={make}&pickup={pickup}&return={ret}");
        var form = Form(cars, $"name=\"b.CarId\" value=\"{car}\"");
        Assert.Contains("action=\"book\"", form);
        var response = await PostAsync(browser, "book", HiddenFields(form));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("/book", response.RequestMessage!.RequestUri!.AbsolutePath); // no id in the URL (D48)
        var page = await response.Content.ReadAsStringAsync();
        Assert.Equal(pickup, InputValue(page, "b.Pickup"));
        Assert.Equal(ret, InputValue(page, "b.Return"));
        Assert.Contains(Money(3000m), page); // 3 days x 1000
        Assert.Contains(string.Format(Text("Public_Book_Busy_Range"), Local(_app.LocalAt(20, 9)), Local(_app.LocalAt(21, 11))), page);
        Assert.DoesNotContain("Other", page); // no data of the other renter
    }

    [Fact]
    public async Task Book_from_cars_without_dates_lets_the_renter_pick_them_and_then_send()
    {
        var make = NewMake();
        var car = await _app.CarAsync(make, "Pick", 1000m);
        var (browser, customerId) = await SignedInRenterWithIdAsync();

        var cars = await browser.GetStringAsync($"cars?make={make}");
        var form = Form(cars, $"name=\"b.CarId\" value=\"{car}\"");
        Assert.DoesNotContain("b.Pickup", form);
        var first = await (await PostAsync(browser, "book", HiddenFields(form))).Content.ReadAsStringAsync();

        Assert.Null(InputValue(first, "b.Pickup"));
        Assert.Null(InputValue(first, "b.Return"));
        Assert.Contains(Text("Public_Book_PickDates"), first);
        Assert.Contains(Text("Public_Book_Busy_None"), first);
        Assert.Matches("<button[^>]*value=\"send\"[^>]*disabled", first);

        // The renter enters dates on the page: the price summary appears.
        var fields = BookFields(first, _app.LocalAt(15, 10), _app.LocalAt(16, 10), "review");
        var priced = await (await PostAsync(browser, "book", fields)).Content.ReadAsStringAsync();
        Assert.Contains(Money(1000m), priced);
        Assert.DoesNotMatch("<button[^>]*value=\"send\"[^>]*disabled", priced);

        // Changing the dates updates the price.
        var changed = await (await PostAsync(browser, "book", BookFields(priced, _app.LocalAt(15, 10), _app.LocalAt(17, 10), "review")))
            .Content.ReadAsStringAsync();
        Assert.Contains(Money(2000m), changed);

        var sent = await PostAsync(browser, "book", BookFields(changed, _app.LocalAt(15, 10), _app.LocalAt(17, 10), "send"));
        Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        Assert.Equal("/my/bookings", new Uri(browser.BaseAddress!, sent.Headers.Location!).PathAndQuery); // nothing in the URL (D48)

        await using var db = await _app.DbAsync();
        var booking = await db.Bookings.SingleAsync(b => b.CustomerId == customerId);
        Assert.Equal((car, BookingStatus.Pending, 2), (booking.CarId, booking.Status, booking.RentalDays));
        Assert.DoesNotContain(booking.Number, sent.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task After_send_the_request_sent_message_shows_once_and_not_after_a_reload()
    {
        var make = NewMake();
        var car = await _app.CarAsync(make, "Once", 1000m);
        var (browser, customerId) = await SignedInRenterWithIdAsync();
        var cars = await browser.GetStringAsync($"cars?make={make}&pickup={Param(_app.LocalAt(30, 10))}&return={Param(_app.LocalAt(31, 10))}");
        var page = await (await PostAsync(browser, "book", HiddenFields(Form(cars, $"name=\"b.CarId\" value=\"{car}\"")))).Content.ReadAsStringAsync();

        var sent = await PostAsync(browser, "book", BookFields(page, _app.LocalAt(30, 10), _app.LocalAt(31, 10), "send"));
        Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        Assert.DoesNotContain("?", sent.Headers.Location!.OriginalString);

        await using var db = await _app.DbAsync();
        var number = (await db.Bookings.SingleAsync(b => b.CustomerId == customerId)).Number;
        var message = string.Format(Text("My_Bookings_Sent"), number);

        var first = await browser.GetStringAsync("my/bookings");
        Assert.Contains(message, first);

        var reload = await browser.GetStringAsync("my/bookings");
        Assert.DoesNotContain(message, reload);
    }

    [Fact]
    public async Task Book_with_conflicting_dates_keeps_the_page_with_a_message_and_send_creates_nothing()
    {
        var make = NewMake();
        var car = await _app.CarAsync(make, "Clash", 1000m);
        var (browser, customerId) = await SignedInRenterWithIdAsync();
        var cars = await browser.GetStringAsync($"cars?make={make}");
        var first = await (await PostAsync(browser, "book", HiddenFields(Form(cars, $"name=\"b.CarId\" value=\"{car}\"")))).Content.ReadAsStringAsync();

        // Someone else takes the car meanwhile; the chosen dates overlap it.
        await _app.BusyAsync(car, _app.LocalAt(25, 10), _app.LocalAt(26, 10));
        var review = await PostAsync(browser, "book", BookFields(first, _app.LocalAt(24, 10), _app.LocalAt(25, 12), "review"));
        var page = await review.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, review.StatusCode);
        Assert.Contains(Text("Error.Bookings.CarNotAvailable"), page);
        Assert.Equal(Param(_app.LocalAt(24, 10)), InputValue(page, "b.Pickup")); // the dates stay to be changed
        Assert.Contains(string.Format(Text("Public_Book_Busy_Range"), Local(_app.LocalAt(25, 9)), Local(_app.LocalAt(26, 11))), page);

        // Sending anyway is refused under the lock (D31) and the page stays.
        var send = await PostAsync(browser, "book", BookFields(page, _app.LocalAt(24, 10), _app.LocalAt(25, 12), "send"));
        Assert.Equal(HttpStatusCode.OK, send.StatusCode);
        Assert.Contains(Text("Error.Bookings.CarNotAvailable"), await send.Content.ReadAsStringAsync());
        await using var db = await _app.DbAsync();
        Assert.False(await db.Bookings.AnyAsync(b => b.CustomerId == customerId));
    }

    [Fact]
    public async Task Book_is_for_signed_in_renters_and_a_plain_get_goes_back_to_cars()
    {
        var car = await _app.CarAsync(NewMake(), "Guard", 1000m);
        var visitor = _app.CreateBrowser();
        var anonymous = await PostAsync(visitor, "book", new Dictionary<string, string> { ["b.CarId"] = car.ToString(CultureInfo.InvariantCulture) });
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        Assert.Contains("Account/Login", anonymous.Headers.Location!.OriginalString);

        var renter = await SignedInRenterAsync();
        var get = await renter.GetAsync("book");
        Assert.Equal(HttpStatusCode.Redirect, get.StatusCode);
        Assert.EndsWith("cars", get.Headers.Location!.OriginalString);
    }

    private static string NewMake() => "Mk" + Guid.NewGuid().ToString("N")[..8];

    private static string Param(DateTime local) => LocalTimeParam.ToParam(local);

    private static string Local(DateTime local) => local.ToString("ddd d MMM yyyy HH:mm", Arabic);

    private static string Money(decimal value) => value.ToString("N2", Arabic);

    /// <summary>Model names of the listed car cards (card titles are "Make Model Year").</summary>
    private static List<string> Models(string html) =>
        System.Text.RegularExpressions.Regex.Matches(html, @"<h2 class=""h5 card-title mb-1"">Mk\w+ (\w+) ")
            .Select(m => m.Groups[1].Value)
            .ToList();

    /// <summary>The /book form fields (token, car) with new dates and the button pressed.</summary>
    private static Dictionary<string, string> BookFields(string bookPage, DateTime pickup, DateTime ret, string step)
    {
        var fields = HiddenFields(Form(bookPage, "name=\"b.Pickup\""));
        fields["b.Pickup"] = Param(pickup);
        fields["b.Return"] = Param(ret);
        fields["b.Step"] = step;
        return fields;
    }

    private string Text(string key)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = Arabic;
        try
        {
            // Same encoder settings as the app: Arabic as-is, only HTML-special characters encoded.
            return HtmlEncoder.Create(UnicodeRanges.All).Encode(_app.Services.GetRequiredService<IStringLocalizer<SharedResource>>()[key].Value);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private async Task<HttpClient> SignedInRenterAsync() => (await SignedInRenterWithIdAsync()).Browser;

    private async Task<(HttpClient Browser, int CustomerId)> SignedInRenterWithIdAsync()
    {
        var (email, customerId) = await _app.RenterAsync();
        var browser = _app.CreateBrowser();
        await SignInAsync(browser, email, CarRentalWebFactory.RenterPassword);
        return (browser, customerId);
    }
}
