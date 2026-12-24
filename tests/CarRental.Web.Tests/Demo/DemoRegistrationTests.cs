using System.Net;
using System.Text.RegularExpressions;
using CarRental.Core.Notifications;
using CarRental.Core.Demo;
using CarRental.Web.Infrastructure.Demo;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using static CarRental.Web.Tests.Infrastructure.HtmlForms;

namespace CarRental.Web.Tests.Demo;

/// <summary>D53, D15: through the real forms, registration in the demo confirms the account at once and still emails the link.</summary>
public class DemoRegistrationTests : IClassFixture<DemoWebFactory>
{
    private readonly DemoWebFactory _app;

    public DemoRegistrationTests(DemoWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task A_visitor_signs_in_right_after_registering_and_the_emailed_link_says_already_confirmed()
    {
        var (browser, email, confirmation) = await RegistrationSteps.RegisterAsync(_app);
        Assert.Contains("Your account is ready", confirmation, StringComparison.Ordinal);
        Assert.DoesNotContain("Account/ResendEmailConfirmation", confirmation, StringComparison.Ordinal);

        await SignInAsync(browser, email, CarRentalWebFactory.RenterPassword);

        var page = await browser.GetStringAsync(await RegistrationSteps.ConfirmationLinkAsync(_app, email));
        Assert.Contains("Your account is already confirmed", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Forgot_password_on_a_shared_demo_account_shows_a_friendly_message()
    {
        var response = await RegistrationSteps.ForgotPasswordAsync(_app, "demo-admin@example.com");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("This demo account is shared by all visitors", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        // Any other address, known or not, gets the usual answer.
        Assert.Equal(HttpStatusCode.Redirect, (await RegistrationSteps.ForgotPasswordAsync(_app, "nobody@visitor.test")).StatusCode);
    }

    [Fact]
    public void The_demo_without_its_password_stops_startup_with_the_setting_to_fill()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [DemoSeeder.SeedFlag] = "true", [DemoSeeder.PasswordKey] = "" });

        var error = Assert.Throws<InvalidOperationException>(builder.AddDemo);
        Assert.Contains("DEMO_PASSWORD", error.Message, StringComparison.Ordinal);
    }
}

/// <summary>D15: on a client site the renter must open the link first.</summary>
public class ClientRegistrationTests : IClassFixture<CarRentalWebFactory>
{
    private readonly CarRentalWebFactory _app;

    public ClientRegistrationTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task Sign_in_is_refused_until_the_link_is_opened_and_opening_it_again_is_friendly()
    {
        var (browser, email, confirmation) = await RegistrationSteps.RegisterAsync(_app);
        Assert.Contains("Check your email", confirmation, StringComparison.Ordinal);

        var login = await browser.GetStringAsync("Account/Login");
        var fields = HiddenFields(Form(login, "Input.Email"));
        fields["Input.Email"] = email;
        fields["Input.Password"] = CarRentalWebFactory.RenterPassword;
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(browser, "Account/Login", fields)).StatusCode); // the form again, not signed in

        var link = await RegistrationSteps.ConfirmationLinkAsync(_app, email);
        Assert.Contains("Your email is confirmed", await browser.GetStringAsync(link), StringComparison.Ordinal);
        Assert.Contains("Your account is already confirmed", await browser.GetStringAsync(link), StringComparison.Ordinal);
        await SignInAsync(browser, email, CarRentalWebFactory.RenterPassword);

        // A broken link offers signing in too, without saying whether the account is confirmed.
        var broken = await browser.GetStringAsync(Regex.Replace(link, "code=.*", "code=broken"));
        Assert.Contains("The link is invalid", broken, StringComparison.Ordinal);
        Assert.Contains("Already confirmed your account?", broken, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Forgot_password_on_a_client_site_answers_the_same_for_every_address()
    {
        var known = await _app.StaffAsync(CarRental.Core.Users.AppRoles.Reception);
        foreach (var email in new[] { known, "demo-admin@example.com" })
        {
            var response = await RegistrationSteps.ForgotPasswordAsync(_app, email);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("ForgotPasswordConfirmation", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_demo_flag_alone_does_not_make_a_client_database_a_demo()
    {
        await using var db = await _app.DbAsync();
        Assert.False(await DemoSeeder.IsDemoDatabaseAsync(db));
        var flagOn = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [DemoSeeder.SeedFlag] = "true" }).Build();
        Assert.False(await new DemoMode(flagOn, new OneDatabase(_app.ConnectionString)).IsActiveAsync());
    }

    private sealed class OneDatabase(string connectionString) : IDbContextFactory<CarRental.Core.Data.AppDbContext>
    {
        public CarRental.Core.Data.AppDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<CarRental.Core.Data.AppDbContext>().UseSqlServer(connectionString).Options);
    }
}

internal static class RegistrationSteps
{
    /// <summary>Sends the "forgot password" form in English.</summary>
    public static async Task<HttpResponseMessage> ForgotPasswordAsync(CarRentalWebFactory app, string email)
    {
        var browser = app.CreateBrowser();
        browser.DefaultRequestHeaders.Add("Cookie", ".AspNetCore.Culture=c%3Den-US%7Cuic%3Den-US");
        var fields = HiddenFields(Form(await browser.GetStringAsync("Account/ForgotPassword"), "Input.Email"));
        fields["Input.Email"] = email;
        return await PostAsync(browser, "Account/ForgotPassword", fields);
    }

    /// <summary>Registers in English through the form; returns the browser, the email and the page shown afterwards.</summary>
    public static async Task<(HttpClient Browser, string Email, string Confirmation)> RegisterAsync(CarRentalWebFactory app)
    {
        var browser = app.CreateBrowser();
        browser.DefaultRequestHeaders.Add("Cookie", ".AspNetCore.Culture=c%3Den-US%7Cuic%3Den-US");
        var email = $"visitor.{Guid.NewGuid():N}@visitor.test";
        var fields = HiddenFields(Form(await browser.GetStringAsync("Account/Register"), "Input.ConfirmPassword"));
        fields["Input.FullName"] = "Visitor";
        fields["Input.Email"] = email;
        fields["Input.Phone"] = "01012345678";
        fields["Input.Password"] = fields["Input.ConfirmPassword"] = CarRentalWebFactory.RenterPassword;
        var response = await PostAsync(browser, "Account/Register", fields);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return (browser, email, WebUtility.HtmlDecode(await browser.GetStringAsync(response.Headers.Location)));
    }

    /// <summary>The link in the confirmation email, which must be a real email for the outbox, not a demo-seed row.</summary>
    public static async Task<string> ConfirmationLinkAsync(CarRentalWebFactory app, string email)
    {
        await using var db = await app.DbAsync();
        var row = await db.Notifications.SingleAsync(n => n.Recipient == email && n.TemplateKey == NotificationTemplateKeys.ConfirmEmail);
        Assert.False(row.IsDemoSeed);
        var href = Regex.Match(row.Body, "href=\"([^\"]*Account/ConfirmEmail[^\"]*)\"").Groups[1].Value;
        return new Uri(WebUtility.HtmlDecode(href)).PathAndQuery.TrimStart('/');
    }
}
