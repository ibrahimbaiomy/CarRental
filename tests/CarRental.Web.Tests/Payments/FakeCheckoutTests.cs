using System.Net;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Users;
using CarRental.Web.Tests.Demo;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using static CarRental.Web.Tests.Infrastructure.HtmlForms;

namespace CarRental.Web.Tests.Payments;

// D34: the whole online payment through the real app: the renter's Pay, the fake checkout page, its signed
// webhook to our endpoint, the booking paid, and the one-time message back in /my/bookings.
public class FakeCheckoutTests : IClassFixture<DemoWebFactory>
{
    private const string RenterEmail = "demo-customer@example.com";
    private const string Password = "Demo-Passw0rd";
    private readonly DemoWebFactory _app;

    public FakeCheckoutTests(DemoWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task Pay_succeeds_pays_the_advance_and_Pay_fails_leaves_the_booking_waiting()
    {
        var (bookingId, number) = await AwaitingOnlinePaymentAsync();
        var browser = _app.CreateBrowser();
        await SignInAsync(browser, RenterEmail, Password);

        // Pay fails: nothing paid, the deadline stays, the renter is told once and can pay again.
        var failed = await PayAsync(browser, bookingId, "fail");
        Assert.Equal(HttpStatusCode.Redirect, failed.StatusCode);
        Assert.EndsWith("my/bookings", failed.Headers.Location!.ToString());
        Assert.NotNull((await LoadAsync(bookingId)).ExpiresAt);
        var page = await browser.GetStringAsync("my/bookings");
        Assert.Contains(Text("My_Bookings_PaymentFailed", number), page);
        Assert.DoesNotContain(Text("My_Bookings_PaymentFailed", number), await browser.GetStringAsync("my/bookings")); // once

        // Pay succeeds: the advance (30 %) is paid on the invoice and the deadline is cleared.
        var due = await OnlineDueAsync(bookingId);
        Assert.True(due > 0m);
        Assert.Equal(HttpStatusCode.Redirect, (await PayAsync(browser, bookingId, "pay")).StatusCode);
        Assert.Null((await LoadAsync(bookingId)).ExpiresAt);
        await using (var db = await _app.DbAsync())
        {
            var payment = await db.Payments.SingleAsync(p => p.BookingId == bookingId && p.Method == PaymentMethod.Online && p.Status == PaymentStatus.Succeeded);
            Assert.Equal((due, false), (payment.Amount, payment.NeedsRefund));
            Assert.NotNull(payment.InvoiceId);
        }

        Assert.Contains(Text("My_Bookings_PaymentReceived", number), await browser.GetStringAsync("my/bookings"));
        Assert.Equal(0m, await OnlineDueAsync(bookingId)); // nothing more to pay online; the rest at pickup
    }

    [Fact]
    public async Task An_unknown_or_used_session_shows_no_pay_buttons()
    {
        var browser = _app.CreateBrowser();
        var page = await browser.GetStringAsync($"fake-gateway/checkout?session={Guid.NewGuid():N}");
        Assert.Contains(Text("FakeGateway_Unavailable"), page);
        Assert.DoesNotContain("name=\"Outcome\"", page);
    }

    /// <summary>The renter's Pay, then the checkout page's button.</summary>
    private async Task<HttpResponseMessage> PayAsync(HttpClient browser, int bookingId, string outcome)
    {
        var url = await StartAsRenterAsync(bookingId);
        Assert.StartsWith("fake-gateway/checkout?session=", url);
        var checkout = await browser.GetStringAsync(url);
        Assert.Contains(Text("FakeGateway_PaySucceeds"), checkout);
        var fields = HiddenFields(Form(checkout, "name=\"Outcome\""));
        fields["Outcome"] = outcome;
        return await PostAsync(browser, url, fields);
    }

    private async Task<string> StartAsRenterAsync(int bookingId)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IActingUser>().ActAs(await RenterIdAsync(), [AppRoles.Customer]);
        var started = await scope.ServiceProvider.GetRequiredService<OnlinePaymentService>().StartAsync(bookingId);
        Assert.True(started.IsSuccess, string.Join(", ", started.Errors.Select(e => e.Code)));
        return started.Value;
    }

    private async Task<decimal> OnlineDueAsync(int bookingId)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IActingUser>().ActAs(await RenterIdAsync(), [AppRoles.Customer]);
        var mine = (await scope.ServiceProvider.GetRequiredService<BookingService>().MyBookingsAsync()).Value.Items;
        return mine.Single(b => b.Id == bookingId).OnlinePaymentDue;
    }

    /// <summary>The demo renter's booking confirmed an hour before seeding, whose advance is due online.</summary>
    private async Task<(int Id, string Number)> AwaitingOnlinePaymentAsync()
    {
        var renter = await RenterIdAsync();
        await using var db = await _app.DbAsync();
        var now = _app.Clock.UtcNow;
        var booking = await db.Bookings.SingleAsync(b => b.Customer!.ApplicationUserId == renter && b.Status == BookingStatus.Confirmed && b.ExpiresAt > now);
        return (booking.Id, booking.Number);
    }

    private async Task<int> RenterIdAsync()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(RenterEmail))!.Id;
    }

    private async Task<Booking> LoadAsync(int id)
    {
        await using var db = await _app.DbAsync();
        return await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == id);
    }

    private string Text(string key, params object[] args)
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("ar-EG");
        try
        {
            var value = _app.Services.GetRequiredService<IStringLocalizer<SharedResource>>()[key].Value;
            return HtmlEncoder.Create(UnicodeRanges.All).Encode(args.Length == 0 ? value : string.Format(value, args));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }
}
