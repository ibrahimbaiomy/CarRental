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
/// The public /cars search (GET form, filters in the query string, D1) and the booking page each car card links
/// to (/book/{slug} with the search dates, D48), through the real app. Pages render in Arabic, the default language.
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
    public async Task Cars_sort_by_is_in_the_query_string_and_kept_by_the_filters()
    {
        var make = NewMake();
        await _app.CarAsync(make, "Cheap", 500m, CarColor.White, 2022);
        await _app.CarAsync(make, "Dear", 1500m, CarColor.White, 2022);
        await _app.CarAsync(make, "Mid", 1000m, CarColor.White, 2022);
        var browser = _app.CreateBrowser();

        var plain = await browser.GetStringAsync($"cars?make={make}");
        Assert.Equal(["Cheap", "Mid", "Dear"], Models(plain)); // price low to high by default (D1)
        Assert.Contains("name=\"sort\" form=\"car-filters-form\"", plain); // part of the filter form: a new search keeps it

        var high = await browser.GetStringAsync($"cars?make={make}&sort=price-desc");
        Assert.Equal(["Dear", "Mid", "Cheap"], Models(high));
        Assert.Matches("<option value=\"price-desc\" selected", high);
        Assert.True(IsChecked(high, "make", make)); // the filters stay with the sort

        Assert.Equal(["Mid", "Dear", "Cheap"], Models(await browser.GetStringAsync($"cars?make={make}&sort=newest")));
        Assert.Equal(["Cheap", "Mid", "Dear"], Models(await browser.GetStringAsync($"cars?make={make}&sort=sideways"))); // unknown = default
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
        // D1, D48: the whole card is one link to /book/{slug}, no buttons in it, no ids, for visitors too.
        Assert.Matches("<a href=\"book/" + make.ToLowerInvariant() + "-alpha-2022-[a-z0-9]+\"[^>]*data-car-title>", all);
        Assert.DoesNotContain("action=\"book\"", all);
        Assert.DoesNotContain(">" + Text("Public_Book_Send") + "<", all);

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
        Assert.Contains("data-result-count=\"1\"", page); // the count in the search strip
        Assert.Contains($"2,000 {Text("Currency_EGP")}", page); // 2 days x 1000 (no tax), a display price without ".00", Western format (D21)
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
        var link = BookLink(cars, "Carry");
        Assert.Equal($"book/{await SlugAsync(car)}?pickup={Uri.EscapeDataString(pickup)}&return={Uri.EscapeDataString(ret)}", link); // slug, never the id (D48)
        var response = await browser.GetAsync(link);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadAsStringAsync();
        // D1: the page body is Interactive Server (prerendered here); no posted form, no "Update price", no autosubmit.
        Assert.Contains("Blazor:{\"type\":\"server\"", page);
        Assert.DoesNotContain("b.Step", page);
        Assert.DoesNotContain("autosubmit", page);
        Assert.DoesNotContain($"value=\"{car}\"", page); // the car id is not in the markup either (protected component state)
        // D65: the dates are the range picker with the search dates.
        Assert.Matches("<button[^>]*id=\"b-dates\"", page);
        Assert.DoesNotContain("datetime-local", page);
        Assert.Contains("openPanel", await browser.GetStringAsync("_content/BlazorKit/blazorkit.js")); // the floating panel script is served
        Assert.Contains(Money(3000m), page); // 3 days x 1000
        Assert.Contains(BusyRange(_app.LocalAt(20, 9), _app.LocalAt(21, 11)), page);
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
        var page = await browser.GetStringAsync(BookLink(cars, "Workshop"));
        Assert.Contains(BusyRange(_app.LocalAt(30, 9), _app.LocalAt(31, 11)), page);
    }

    [Fact]
    public async Task Book_from_cars_without_dates_asks_for_them_and_send_waits()
    {
        var make = NewMake();
        var car = await _app.CarAsync(make, "Pick", 1000m);
        var browser = await SignedInRenterAsync();

        var cars = await browser.GetStringAsync($"cars?make={make}");
        var link = BookLink(cars, "Pick");
        Assert.Equal($"book/{await SlugAsync(car)}", link); // no dates searched, none carried
        var first = await browser.GetStringAsync(link);

        Assert.Contains(Text("Public_Book_PickDates"), first);
        Assert.Contains(Text("Public_Book_Busy_None"), first);
        Assert.Matches("<button[^>]*disabled[^>]*>\\s*" + System.Text.RegularExpressions.Regex.Escape(Text("Public_Book_Send")), first);
    }

    [Fact]
    public async Task After_send_the_request_sent_message_shows_once_and_not_after_a_reload()
    {
        var (browser, customerId) = await SignedInRenterWithIdAsync();
        await using var db = await _app.DbAsync();
        var userId = (await db.Customers.SingleAsync(c => c.Id == customerId)).ApplicationUserId!.Value;

        // What "Send request" leaves for /my/bookings after CreateAsync succeeds (nothing in the URL, D48).
        _app.Services.GetRequiredService<SentBookingNotice>().Set(userId, "BK-TEST-000001");
        var message = string.Format(Text("My_Bookings_Sent"), "BK-TEST-000001");

        var first = await browser.GetStringAsync("my/bookings");
        Assert.Contains(message, first);

        var reload = await browser.GetStringAsync("my/bookings");
        Assert.DoesNotContain(message, reload);
    }

    [Fact]
    public async Task Book_with_conflicting_dates_shows_a_message_and_the_busy_period()
    {
        var make = NewMake();
        var car = await _app.CarAsync(make, "Clash", 1000m);
        var browser = await SignedInRenterAsync();
        // Someone else takes the car meanwhile; the chosen dates overlap it.
        await _app.BusyAsync(car, _app.LocalAt(25, 10), _app.LocalAt(26, 10));
        var response = await browser.GetAsync($"book/{await SlugAsync(car)}?pickup={Param(_app.LocalAt(24, 10))}&return={Param(_app.LocalAt(25, 12))}");
        var page = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(Text("Error.Bookings.CarNotAvailable"), page);
        Assert.Contains(BusyRange(_app.LocalAt(25, 9), _app.LocalAt(26, 11)), page);
        Assert.Matches("<button[^>]*disabled[^>]*>\\s*" + System.Text.RegularExpressions.Regex.Escape(Text("Public_Book_Send")), page);
    }

    [Fact]
    public async Task Visitors_use_the_whole_booking_page_and_only_sending_asks_them_to_sign_in()
    {
        var make = NewMake();
        var car = await _app.CarAsync(make, "Guard", 1000m);
        var slug = await SlugAsync(car);
        var pickup = Param(_app.LocalAt(15, 10));
        var ret = Param(_app.LocalAt(17, 10));
        var visitor = _app.CreateBrowser();

        // D1: open to visitors, with the price for the carried dates and the send button ready.
        var response = await visitor.GetAsync($"book/{slug}?pickup={pickup}&return={ret}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadAsStringAsync();
        Assert.Contains(Money(2000m), page);
        Assert.Matches("<button[^>]*>\\s*" + System.Text.RegularExpressions.Regex.Escape(Text("Public_Book_Send")), page);
        Assert.DoesNotMatch("<button[^>]*disabled[^>]*>\\s*" + System.Text.RegularExpressions.Regex.Escape(Text("Public_Book_Send")), page);
        Assert.Contains(Text("Public_Book_SignInToSend"), page);
        Assert.Contains($"Account/Register?ReturnUrl=%2Fbook%2F{slug}%3Fpickup%3D", page); // back to this page with the dates, nothing personal
        Assert.DoesNotContain(Text("Public_Book_LicenseWarning"), page); // no licence to check yet
        Assert.Contains("js/book-draft", page); // the choices are kept in the browser until sent or signed out

        // Any case finds the car; an unknown or hidden car is the "not found" page; /book alone goes to /cars.
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync($"book/{slug.ToUpperInvariant()}")).StatusCode);
        var unknown = await visitor.GetAsync("book/no-such-car-1999");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Contains(Text("NotFound_Title"), await unknown.Content.ReadAsStringAsync());
        var hidden = await _app.CarAsync(NewMake(), "Hidden", 1000m);
        await (await _app.DbAsync()).Cars.Where(c => c.Id == hidden).ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CarStatus.OutOfService));
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"book/{await SlugAsync(hidden)}")).StatusCode);
        var plain = await visitor.GetAsync("book");
        Assert.Equal(HttpStatusCode.Redirect, plain.StatusCode);
        Assert.EndsWith("cars", plain.Headers.Location!.OriginalString);

        // Staff see the page with the hint to book from the admin area, not the send button.
        var staff = _app.CreateBrowser();
        await SignInAsync(staff, await _app.StaffAsync(CarRental.Core.Users.AppRoles.Reception), CarRentalWebFactory.RenterPassword);
        var staffPage = await staff.GetStringAsync($"book/{slug}");
        Assert.Contains(Text("Public_Book_StaffHint"), staffPage);
        Assert.DoesNotMatch("<button[^>]*>\\s*" + System.Text.RegularExpressions.Regex.Escape(Text("Public_Book_Send")), staffPage);
        Assert.Contains(Text("Public_Book_StaffHint"), await staff.GetStringAsync($"cars?make={make}")); // and on the cards
    }

    [Fact]
    public async Task Sign_in_and_register_keep_the_return_to_the_booking_page_and_sign_out_clears_the_drafts()
    {
        var back = Uri.EscapeDataString("/book/kia-rio-2024?pickup=2030-01-10T10:00&return=2030-01-12T10:00");
        var visitor = _app.CreateBrowser();

        Assert.Contains($"href=\"Account/Register?ReturnUrl={back}\"", await visitor.GetStringAsync($"Account/Login?ReturnUrl={back}"));
        Assert.Contains($"href=\"Account/Login?ReturnUrl={back}\"", await visitor.GetStringAsync($"Account/Register?ReturnUrl={back}"));

        // After registering: sign in back to the page (same tab), else to the newest draft kept in the browser.
        var confirmation = await visitor.GetStringAsync($"Account/RegisterConfirmation?ReturnUrl={back}");
        Assert.Contains($"href=\"Account/Login?ReturnUrl={back}\"", confirmation);
        Assert.DoesNotContain("data-book-resume", confirmation);
        Assert.Contains("data-book-resume=\"Account/Login\"", await visitor.GetStringAsync("Account/RegisterConfirmation"));
        Assert.DoesNotContain("ReturnUrl=", await visitor.GetStringAsync("Account/RegisterConfirmation?ReturnUrl=https%3A%2F%2Fevil.example"));

        var script = await visitor.GetStringAsync("js/book-draft.js");
        Assert.Contains("24 * 60 * 60 * 1000", script); // kept for 24 hours
        Assert.Contains("data-clear-book-drafts", script);

        var renter = await SignedInRenterAsync();
        Assert.Contains("data-clear-book-drafts", await renter.GetStringAsync("my/bookings")); // the sign-out form clears them
    }

    private static string NewMake() => "Mk" + Guid.NewGuid().ToString("N")[..8];

    private static string Param(DateTime local) => LocalTimeParam.ToParam(local);

    private static string Local(DateTime local) => local.ToString("ddd d MMM yyyy HH:mm", Arabic);

    /// <summary>A busy period line as rendered: the dates are direction-isolated runs (Bidi.Format, UI guidelines §1.4).</summary>
    private string BusyRange(DateTime from, DateTime to) =>
        string.Format(Text("Public_Book_Busy_Range"), $"<bdi dir=\"ltr\">{Local(from)}</bdi>", $"<bdi dir=\"ltr\">{Local(to)}</bdi>");

    // D21: Western digits and punctuation on Arabic pages too (1,000.00).
    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Book_forces_the_driver_for_a_renter_whose_licence_would_block()
    {
        var db = await _app.DbAsync();
        await db.RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.DriverEnabled, true).SetProperty(x => x.DriverDailyFee, 150m));
        try
        {
            var make = NewMake();
            var car = await _app.CarAsync(make, "Drive", 1000m);
            var browser = await SignedInRenterAsync(); // no licence data (D16)
            var pickup = _app.LocalAt(30, 10);
            var ret = _app.LocalAt(31, 10);

            var cars = await browser.GetStringAsync($"cars?make={make}&pickup={Param(pickup)}&return={Param(ret)}");
            var page = await browser.GetStringAsync(BookLink(cars, "Drive"));

            // D26: checked and locked, explained; the licence warning card is not shown. CreateAsync forces it too (Core tests).
            Assert.Matches("<input id=\"b-driver\"[^>]*checked[^>]*disabled", page);
            Assert.Contains(Text("Public_Book_DriverForced"), page);
            Assert.DoesNotContain(Text("Public_Book_LicenseWarning"), page);
            Assert.Contains(Money(1150m), page); // 1 day + driver, before tax
        }
        finally
        {
            await (await _app.DbAsync()).RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.DriverEnabled, false).SetProperty(x => x.DriverDailyFee, 0m));
        }
    }

    [Fact]
    public async Task Book_offers_delivery_only_when_the_service_is_on()
    {
        var make = NewMake();
        var car = await _app.CarAsync(make, "Deliver", 1000m);
        var browser = await SignedInRenterAsync();
        var cars = await browser.GetStringAsync($"cars?make={make}&pickup={Param(_app.LocalAt(40, 10))}&return={Param(_app.LocalAt(41, 10))}");
        var bookLink = BookLink(cars, "Deliver");

        // Off (the default): nothing about delivery on the page.
        var off = await browser.GetStringAsync(bookLink);
        Assert.DoesNotContain("b-delivery", off);
        Assert.DoesNotContain(Text("Bookings_PickupMethod"), off);

        var db = await _app.DbAsync();
        await db.RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.DeliveryEnabled, true)
            .SetProperty(x => x.DeliveryFee, 150m).SetProperty(x => x.CollectionFee, 100m));
        try
        {
            // On: both options, unticked, no address field until one is ticked (D66); the price is the rental alone.
            var page = await browser.GetStringAsync(bookLink);
            Assert.Contains("id=\"b-delivery\"", page);
            Assert.Contains("id=\"b-collection\"", page);
            Assert.DoesNotContain("b-delivery-address", page);
            Assert.DoesNotContain("b-collection-address", page);
            Assert.Contains(Text("Public_Book_PickupAtOffice"), page);
            Assert.Contains(Money(150m), page);
            Assert.Contains(Money(1000m), page);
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
        var bookLink = BookLink(cars, "Terms");

        var plain = await browser.GetStringAsync(bookLink);
        Assert.Contains(string.Format(CultureInfo.InvariantCulture, Text("Public_Book_TitleCar"), $"{make} Terms"), plain);
        Assert.Contains(Text("Public_Book_Before_Title"), plain);
        Assert.Contains(Text("Public_Book_HowManual"), plain);
        Assert.DoesNotContain("wa.me", plain); // no company phone
        Assert.Contains(Text("Public_Book_Before_Terms"), plain); // built from the settings, always shown (D67)
        Assert.Contains("data-rental-terms", plain);
        Assert.DoesNotContain(Text("Public_Book_Before_AdditionalTerms"), plain); // no additional terms

        var db = await _app.DbAsync();
        await db.RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.CompanyPhone, "01001234567")
            .SetProperty(x => x.AdditionalTermsAr, "السائق يجب أن يحمل رخصة سارية.\nممنوع التدخين."));
        try
        {
            var page = await browser.GetStringAsync(bookLink);
            Assert.Contains("href=\"https://wa.me/201001234567?text=", page);
            Assert.Contains(Text("Public_Book_Before_AdditionalTerms"), page);
            Assert.Contains("ممنوع التدخين.", page);
        }
        finally
        {
            await (await _app.DbAsync()).RentalSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.CompanyPhone, (string?)null)
                .SetProperty(x => x.AdditionalTermsAr, (string?)null));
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

    /// <summary>The booking page link of the car card with this model (the card's one link, HTML-decoded).</summary>
    private static string BookLink(string html, string model) =>
        System.Net.WebUtility.HtmlDecode(Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<a href=\"([^\"]+)\"[^>]*data-car-title>Mk\\w+ " + model + " "))
            .Groups[1].Value);

    private async Task<string> SlugAsync(int carId)
    {
        await using var db = await _app.DbAsync();
        return await db.Cars.Where(c => c.Id == carId).Select(c => c.Slug).SingleAsync();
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
