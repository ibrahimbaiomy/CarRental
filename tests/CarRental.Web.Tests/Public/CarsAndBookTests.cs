using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using CarRental.Core.Bookings;
using CarRental.Core.Fleet;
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
    private static readonly CultureInfo Arabic = CarRental.Core.Common.DisplayCultures.Arabic;
    private readonly CarRentalWebFactory _app;

    public CarsAndBookTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task Cars_lists_every_visible_car_and_applies_the_query_string_filters()
    {
        var make = NewMake();
        await _app.CarAsync(make, "Alpha", 700m, CarColor.White, 2022);
        var black = await _app.CarAsync(make, "Beta", 900m, CarColor.Black, 2024);
        await _app.BusyAsync(black, _app.LocalAt(5, 10), _app.LocalAt(6, 10)); // booked, still listed without dates

        var browser = _app.CreateBrowser();
        var all = await browser.GetStringAsync($"cars?make={make}");
        Assert.Equal(["Alpha", "Beta"], Models(all));
        Assert.True(IsChecked(all, "make", make)); // make checkboxes built from the cars
        Assert.Contains("id=\"car-filters-toggle\" type=\"checkbox\" class=\"drawer-toggle\"", all); // side panel, a drawer on phones (no JavaScript)
        Assert.Contains("Account/Login?ReturnUrl=", all); // visitors sign in to book
        Assert.DoesNotContain("name=\"b.CarId\"", all);

        // Colors: the fixed list in the page language, matched by name in any case; unknown names and numbers are ignored.
        Assert.Equal(Enum.GetNames<CarColor>(), ColorOptions(all));
        Assert.Contains($"<span data-car-color>{Text("CarColor_White")}</span>", all);
        Assert.Equal(["Alpha"], Models(await browser.GetStringAsync($"cars?make={make}&color=White")));
        Assert.Equal(["Alpha"], Models(await browser.GetStringAsync($"cars?make={make}&color=white")));
        Assert.Empty(Models(await browser.GetStringAsync($"cars?make={make}&color=Silver")));
        Assert.Equal(["Alpha", "Beta"], Models(await browser.GetStringAsync($"cars?make={make}&color=Purple")));
        Assert.Equal(["Alpha", "Beta"], Models(await browser.GetStringAsync($"cars?make={make}&color=1")));
        Assert.Contains($"<option value=\"White\" selected>{Text("CarColor_White")}</option>", await browser.GetStringAsync($"cars?make={make}&color=White"));
        Assert.Equal(["Beta"], Models(await browser.GetStringAsync($"cars?make={make}&priceFrom=800&priceTo=1000")));
        Assert.Equal(["Alpha", "Beta"], Models(await browser.GetStringAsync($"cars?make={make}&mileageFrom=10000&mileageTo=30000")));
        Assert.Empty(Models(await browser.GetStringAsync($"cars?make={make}&mileageFrom=30000")));
        Assert.Equal(["Alpha"], Models(await browser.GetStringAsync($"cars?make={make}&model=Alpha")));
        Assert.Equal(["Alpha", "Beta"], Models(await browser.GetStringAsync($"cars?make={make}&yearFrom=not-a-number"))); // unreadable = not set
    }

    [Fact]
    public async Task Cars_year_range_from_and_to()
    {
        var make = NewMake();
        await _app.CarAsync(make, "Old", 500m, year: 2019);
        await _app.CarAsync(make, "Mid", 600m, year: 2022);
        await _app.CarAsync(make, "New", 700m, year: 2025);

        var browser = _app.CreateBrowser();
        Assert.Equal(["Mid", "New"], Models(await browser.GetStringAsync($"cars?make={make}&yearFrom=2022")));
        Assert.Equal(["Old", "Mid"], Models(await browser.GetStringAsync($"cars?make={make}&yearTo=2022")));
        var both = await browser.GetStringAsync($"cars?make={make}&yearFrom=2020&yearTo=2024");
        Assert.Equal(["Mid"], Models(both));
        Assert.Equal("2020", InputValue(both, "yearFrom")); // the panel keeps the range
        Assert.Equal("2024", InputValue(both, "yearTo"));
    }

    [Fact]
    public async Task Cars_category_make_and_model_take_repeated_keys_and_the_panel_keeps_them_ticked()
    {
        var (toyota, kia, fiat) = (NewMake(), NewMake(), NewMake());
        var (cat1, cat2) = (await _app.CategoryAsync(), await _app.CategoryAsync());
        await _app.CarAsync(toyota, "Corolla", 500m, categorySlug: cat1);
        await _app.CarAsync(toyota, "Yaris", 600m, categorySlug: cat2);
        await _app.CarAsync(kia, "Rio", 700m, categorySlug: cat1);
        await _app.CarAsync(fiat, "Tipo", 800m, categorySlug: cat2);

        var browser = _app.CreateBrowser();
        var makes = await browser.GetStringAsync($"cars?make={toyota}&make={kia.ToLowerInvariant()}");
        Assert.Equal(["Corolla", "Yaris", "Rio"], Models(makes));
        Assert.True(IsChecked(makes, "make", toyota));
        Assert.True(IsChecked(makes, "make", kia)); // matched case-insensitively
        Assert.False(IsChecked(makes, "make", fiat));

        var categories = await browser.GetStringAsync($"cars?category={cat1}&category={cat2}&make={toyota}&make={kia}&make={fiat}");
        Assert.Equal(["Corolla", "Yaris", "Rio", "Tipo"], Models(categories));
        Assert.True(IsChecked(categories, "category", cat1));
        Assert.True(IsChecked(categories, "category", cat2));
        Assert.Equal(["Corolla", "Rio"], Models(await browser.GetStringAsync($"cars?category={cat1}&make={toyota}&make={kia}&make={fiat}")));

        var models = await browser.GetStringAsync($"cars?make={toyota}&make={kia}&model=Yaris&model=Rio");
        Assert.Equal(["Yaris", "Rio"], Models(models));
        Assert.True(IsChecked(models, "model", "Yaris"));
        Assert.True(IsChecked(models, "model", "Rio"));
    }

    [Fact]
    public async Task Cars_model_list_follows_the_selected_makes_and_drops_models_that_no_longer_match()
    {
        var (toyota, kia) = (NewMake(), NewMake());
        await _app.CarAsync(toyota, "Corolla", 500m);
        await _app.CarAsync(toyota, "Yaris", 600m);
        await _app.CarAsync(kia, "Sportage", 700m);

        var browser = _app.CreateBrowser();

        // No make selected: every model is offered.
        var none = await browser.GetStringAsync("cars");
        Assert.Subset(OfferedModels(none).ToHashSet(), new HashSet<string> { "Corolla", "Yaris", "Sportage" });

        // Toyota selected: only Toyota models are offered; Kia's stay in the page hidden, for the script.
        var onlyToyota = await browser.GetStringAsync($"cars?make={toyota}");
        Assert.Contains("Corolla", OfferedModels(onlyToyota));
        Assert.Contains("Yaris", OfferedModels(onlyToyota));
        Assert.DoesNotContain("Sportage", OfferedModels(onlyToyota));
        Assert.Contains("Sportage", HiddenModels(onlyToyota));

        // Sportage was picked with Kia, then Kia was unticked: Sportage is dropped (not ticked, not applied).
        var stale = await browser.GetStringAsync($"cars?make={toyota}&model=Sportage");
        Assert.Equal(["Corolla", "Yaris"], Models(stale));
        Assert.False(IsChecked(stale, "model", "Sportage"));

        // A model that still matches is kept with the stale one dropped.
        var mixed = await browser.GetStringAsync($"cars?make={toyota}&model=Sportage&model=Yaris");
        Assert.Equal(["Yaris"], Models(mixed));
        Assert.True(IsChecked(mixed, "model", "Yaris"));
    }

    [Fact]
    public async Task Cars_paging_keeps_the_repeated_keys()
    {
        var (a, b) = (NewMake(), NewMake());
        for (var i = 0; i < 7; i++)
        {
            await _app.CarAsync(a, "Page", 100m + i);
            await _app.CarAsync(b, "Page", 200m + i);
        }

        var browser = _app.CreateBrowser();
        var first = await browser.GetStringAsync($"cars?make={a}&make={b}");
        var next = System.Text.RegularExpressions.Regex.Match(first, @"href=""([^""]*page=2[^""]*)""").Groups[1].Value;
        var url = new Uri(browser.BaseAddress!, System.Net.WebUtility.HtmlDecode(next));
        Assert.Contains($"make={a}", url.Query);
        Assert.Contains($"make={b}", url.Query);
        Assert.Equal(2, Models(await browser.GetStringAsync(url)).Count); // 14 cars, 12 per page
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
        Assert.Contains("2,000.00", page); // 2 days x 1000 (default settings: no tax), Western format on the Arabic page (D21)
        Assert.DoesNotContain('٫', page); // Arabic decimal separator
        Assert.DoesNotContain('٬', page); // Arabic thousands separator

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
        // D65: the dates are the interactive range picker (prerendered, then Interactive Server), hidden inputs for the form.
        Assert.Matches("<button[^>]*id=\"b-dates\"", page);
        Assert.Contains("Blazor:{\"type\":\"server\"", page);
        Assert.DoesNotContain("datetime-local", page);
        Assert.Contains("openPanel", await browser.GetStringAsync("_content/BlazorKit/blazorkit.js")); // the floating panel script is served
        Assert.Contains(Money(3000m), page); // 3 days x 1000
        Assert.Contains(string.Format(Text("Public_Book_Busy_Range"), Local(_app.LocalAt(20, 9)), Local(_app.LocalAt(21, 11))), page);
        Assert.DoesNotContain("Other", page); // no data of the other renter
    }

    [Fact]
    public async Task Maintenance_hides_the_car_for_its_dates_and_shows_as_a_busy_period()
    {
        var make = NewMake();
        var car = await _app.CarAsync(make, "Workshop", 1000m);
        await _app.CarAsync(make, "Ready", 1000m);
        await _app.MaintenanceAsync(car, _app.LocalAt(30, 10), _app.LocalAt(31, 10));
        var browser = await SignedInRenterAsync();

        // Listed without dates (D1), hidden for dates inside the maintenance plus the turnaround.
        Assert.Equal(["Ready", "Workshop"], Models(await browser.GetStringAsync($"cars?make={make}")).Order());
        var during = await browser.GetStringAsync($"cars?make={make}&pickup={Param(_app.LocalAt(29, 9))}&return={Param(_app.LocalAt(30, 9, 30))}");
        Assert.Equal(["Ready"], Models(during));

        var cars = await browser.GetStringAsync($"cars?make={make}");
        var page = await (await PostAsync(browser, "book", HiddenFields(Form(cars, $"name=\"b.CarId\" value=\"{car}\"")))).Content.ReadAsStringAsync();
        Assert.Contains(string.Format(Text("Public_Book_Busy_Range"), Local(_app.LocalAt(30, 9)), Local(_app.LocalAt(31, 11))), page);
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

    // D21: Western digits and punctuation on Arabic pages too (1,000.00).
    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Book_forces_the_driver_for_a_renter_whose_licence_would_block_and_sends_it()
    {
        var db = await _app.DbAsync();
        await db.RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.DriverEnabled, true).SetProperty(x => x.DriverDailyFee, 150m));
        try
        {
            var make = NewMake();
            var car = await _app.CarAsync(make, "Drive", 1000m);
            var (browser, customerId) = await SignedInRenterWithIdAsync(); // no licence data (D16)
            var pickup = _app.LocalAt(30, 10);
            var ret = _app.LocalAt(31, 10);

            var cars = await browser.GetStringAsync($"cars?make={make}&pickup={Param(pickup)}&return={Param(ret)}");
            var page = await (await PostAsync(browser, "book", HiddenFields(Form(cars, $"name=\"b.CarId\" value=\"{car}\"")))).Content.ReadAsStringAsync();

            // D26: checked and locked, sent as a hidden field, explained; the licence warning card is not shown.
            Assert.Matches("<input type=\"hidden\" name=\"b.WithDriver\" value=\"true\"", page);
            Assert.Matches("<input id=\"b-driver\"[^>]*checked[^>]*disabled", page);
            Assert.Contains(Text("Public_Book_DriverForced"), page);
            Assert.DoesNotContain(Text("Public_Book_LicenseWarning"), page);
            Assert.Contains(Money(1150m), page); // 1 day + driver, before tax

            var fields = BookFields(page, pickup, ret, "send");
            Assert.Equal(HttpStatusCode.Found, (await PostAsync(browser, "book", fields)).StatusCode); // to /my/bookings
            var booking = await (await _app.DbAsync()).Bookings.SingleAsync(b => b.CustomerId == customerId);
            Assert.True(booking.WithDriver);
        }
        finally
        {
            await (await _app.DbAsync()).RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.DriverEnabled, false).SetProperty(x => x.DriverDailyFee, 0m));
        }
    }

    [Fact]
    public async Task Book_offers_delivery_when_the_service_is_on_and_sends_the_addresses()
    {
        var make = NewMake();
        var car = await _app.CarAsync(make, "Deliver", 1000m);
        var (browser, customerId) = await SignedInRenterWithIdAsync();
        var pickup = _app.LocalAt(40, 10);
        var ret = _app.LocalAt(41, 10);
        var cars = await browser.GetStringAsync($"cars?make={make}&pickup={Param(pickup)}&return={Param(ret)}");
        var bookForm = HiddenFields(Form(cars, $"name=\"b.CarId\" value=\"{car}\""));

        // Off (the default): nothing about delivery on the page.
        var off = await (await PostAsync(browser, "book", bookForm)).Content.ReadAsStringAsync();
        Assert.DoesNotContain("b.WithDelivery", off);

        var db = await _app.DbAsync();
        await db.RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.DeliveryEnabled, true)
            .SetProperty(x => x.DeliveryFee, 150m).SetProperty(x => x.CollectionFee, 100m));
        try
        {
            var page = await (await PostAsync(browser, "book", bookForm)).Content.ReadAsStringAsync();
            Assert.Contains("name=\"b.WithDelivery\"", page);
            Assert.Contains("name=\"b.WithCollection\"", page);

            var fields = BookFields(page, pickup, ret, "review");
            fields["b.WithDelivery"] = "true";
            fields["b.WithCollection"] = "true";
            var priced = await (await PostAsync(browser, "book", fields)).Content.ReadAsStringAsync();
            Assert.Contains("name=\"b.DeliveryAddress\"", priced);
            Assert.Contains(Money(1250m), priced); // 1 day + delivery + collection, before tax

            fields["b.Step"] = "send";
            fields["b.DeliveryAddress"] = "12 Nile St";
            fields["b.CollectionAddress"] = "5 Tahrir Sq";
            Assert.Equal(HttpStatusCode.Found, (await PostAsync(browser, "book", fields)).StatusCode);
            var booking = await (await _app.DbAsync()).Bookings.SingleAsync(b => b.CustomerId == customerId);
            Assert.Equal((true, "12 Nile St", true, "5 Tahrir Sq", 1250m),
                (booking.WithDelivery, booking.DeliveryAddress, booking.WithCollection, booking.CollectionAddress, booking.Subtotal));
        }
        finally
        {
            await (await _app.DbAsync()).RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.DeliveryEnabled, false));
        }
    }

    [Fact]
    public async Task Book_shows_the_car_title_photos_contact_link_and_before_you_rent()
    {
        var make = NewMake();
        var car = await _app.CarAsync(make, "Terms", 1000m);
        var (browser, _) = await SignedInRenterWithIdAsync();
        var cars = await browser.GetStringAsync($"cars?make={make}");
        var bookForm = HiddenFields(Form(cars, $"name=\"b.CarId\" value=\"{car}\""));

        var plain = await (await PostAsync(browser, "book", bookForm)).Content.ReadAsStringAsync();
        Assert.Contains(string.Format(CultureInfo.InvariantCulture, Text("Public_Book_TitleCar"), $"{make} Terms"), plain);
        Assert.Contains(Text("Public_Book_Before_Title"), plain);
        Assert.Contains(Text("Public_Book_HowManual"), plain);
        Assert.DoesNotContain("wa.me", plain); // no company phone
        Assert.DoesNotContain(Text("Public_Book_Before_Terms"), plain); // no terms

        var db = await _app.DbAsync();
        await db.RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.CompanyPhone, "01001234567")
            .SetProperty(x => x.RentalTermsAr, "السائق يجب أن يحمل رخصة سارية.\nممنوع التدخين."));
        try
        {
            var page = await (await PostAsync(browser, "book", bookForm)).Content.ReadAsStringAsync();
            Assert.Contains("href=\"https://wa.me/201001234567?text=", page);
            Assert.Contains(Text("Public_Book_Before_Terms"), page);
            Assert.Contains("ممنوع التدخين.", page);
        }
        finally
        {
            await (await _app.DbAsync()).RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.CompanyPhone, (string?)null)
                .SetProperty(x => x.RentalTermsAr, (string?)null));
        }
    }

    /// <summary>Model names of the listed car cards (card titles are "Make Model Year").</summary>
    private static List<string> Models(string html) =>
        System.Text.RegularExpressions.Regex.Matches(html, @"data-car-title>Mk\w+ (\w+) ")
            .Select(m => m.Groups[1].Value)
            .ToList();

    /// <summary>Model names in the filter panel, offered (visible) or hidden (not a model of the selected makes).</summary>
    private static List<string> OfferedModels(string html) => ModelOptions(html).Where(o => !o.Hidden).Select(o => o.Name).ToList();

    private static List<string> HiddenModels(string html) => ModelOptions(html).Where(o => o.Hidden).Select(o => o.Name).ToList();

    private static IEnumerable<(string Name, bool Hidden)> ModelOptions(string html) =>
        System.Text.RegularExpressions.Regex.Matches(html, @"\sdata-model-option([^>]*)>\s*<input[^>]*value=""([^""]*)""")
            .Select(m => (System.Net.WebUtility.HtmlDecode(m.Groups[2].Value), System.Text.RegularExpressions.Regex.IsMatch(m.Groups[1].Value, @"\shidden\b")));

    /// <summary>The /book form fields (token, car) with new dates and the button pressed.</summary>
    private static Dictionary<string, string> BookFields(string bookPage, DateTime pickup, DateTime ret, string step)
    {
        var fields = HiddenFields(Form(bookPage, "name=\"b.Pickup\""));
        fields["b.Pickup"] = Param(pickup);
        fields["b.Return"] = Param(ret);
        fields["b.Step"] = step;
        return fields;
    }

    /// <summary>The option values of the color select, in page order (the "any" option has no value).</summary>
    private static string[] ColorOptions(string html)
    {
        var select = System.Text.RegularExpressions.Regex.Match(html, @"<select id=""s-color""[\s\S]*?</select>").Value;
        return System.Text.RegularExpressions.Regex.Matches(select, "<option value=\"([^\"]+)\"")
            .Select(m => m.Groups[1].Value).ToArray();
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
