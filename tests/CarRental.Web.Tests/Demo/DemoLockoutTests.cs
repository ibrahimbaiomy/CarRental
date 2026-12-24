using System.Globalization;
using System.Net;
using CarRental.Core.Users;
using CarRental.Web.Infrastructure.Security;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static CarRental.Web.Tests.Infrastructure.HtmlForms;

namespace CarRental.Web.Tests.Demo;

/// <summary>The demo with real client addresses, so each test signs in from its own.</summary>
public sealed class DemoLockoutWebFactory : DemoWebFactory
{
    protected override void AddSettings(IWebHostBuilder builder)
    {
        base.AddSettings(builder);
        SignInAttempts.UseClientAddresses(builder);
    }
}

public sealed class ClientLockoutWebFactory : CarRentalWebFactory
{
    protected override void AddSettings(IWebHostBuilder builder) => SignInAttempts.UseClientAddresses(builder);
}

/// <summary>D18, D53: through the real sign-in form, wrong passwords never lock the demo's shared accounts.</summary>
public class DemoLockoutTests : IClassFixture<DemoLockoutWebFactory>
{
    private readonly DemoLockoutWebFactory _app;

    public DemoLockoutTests(DemoLockoutWebFactory app)
    {
        _app = app;
    }

    [Theory]
    [InlineData("demo-admin@example.com", 1)]
    [InlineData("demo-operations@example.com", 2)]
    [InlineData("demo-accountant@example.com", 3)]
    [InlineData("DEMO-Reception@example.com", 4)]
    [InlineData("demo-customer@example.com", 5)]
    public async Task Wrong_passwords_do_not_lock_a_shared_account(string email, int client)
    {
        Assert.False(await SignInAttempts.IsLockedAfterWrongPasswordsAsync(_app, email, "Demo-Passw0rd", $"203.0.113.{client}"));
    }

    [Fact]
    public async Task Wrong_passwords_lock_an_account_a_visitor_registered()
    {
        var (_, email, _) = await RegistrationSteps.RegisterAsync(_app);
        Assert.True(await SignInAttempts.IsLockedAfterWrongPasswordsAsync(_app, email, CarRentalWebFactory.RenterPassword, "203.0.113.20"));
    }

    [Fact]
    public async Task The_limit_per_client_address_still_applies_to_a_shared_account()
    {
        using var browser = SignInAttempts.Browser(_app, "203.0.113.30");
        for (var i = 0; i < SignInAttempts.PerAddress; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await SignInAttempts.TryAsync(browser, "demo-admin@example.com", "wrong")).StatusCode);
        }

        var limited = await SignInAttempts.TryAsync(browser, "demo-admin@example.com", "Demo-Passw0rd");
        Assert.Equal(HttpStatusCode.SeeOther, limited.StatusCode);
        Assert.Contains(RateLimitPolicies.RejectedQueryFlag, limited.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }
}

/// <summary>D18: on a client site every account locks, also one with a demo email address.</summary>
public class ClientLockoutTests : IClassFixture<ClientLockoutWebFactory>
{
    private readonly ClientLockoutWebFactory _app;

    public ClientLockoutTests(ClientLockoutWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task Wrong_passwords_lock_every_account()
    {
        const string demoAddress = "demo-admin@example.com";
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = demoAddress, Email = demoAddress, FullName = "Client Admin", EmailConfirmed = true };
            Assert.True((await users.CreateAsync(user, CarRentalWebFactory.RenterPassword)).Succeeded);
        }

        Assert.True(await SignInAttempts.IsLockedAfterWrongPasswordsAsync(_app, demoAddress, CarRentalWebFactory.RenterPassword, "203.0.113.1"));
        Assert.True(await SignInAttempts.IsLockedAfterWrongPasswordsAsync(_app, await _app.StaffAsync(AppRoles.Reception), CarRentalWebFactory.RenterPassword, "203.0.113.2"));
    }
}

internal static class SignInAttempts
{
    /// <summary>More than the five wrong passwords and the right one a lockout test posts.</summary>
    public const int PerAddress = 8;

    private const int LockoutAfter = 5;

    public static void UseClientAddresses(IWebHostBuilder builder)
    {
        builder.UseSetting("FORWARDEDHEADERS_ENABLED", "true");
        builder.UseSetting("RateLimiting:AccountForms:PermitLimit", PerAddress.ToString(CultureInfo.InvariantCulture));
        builder.UseSetting("RateLimiting:AccountForms:WindowSeconds", "600");
    }

    public static HttpClient Browser(CarRentalWebFactory app, string clientIp)
    {
        var browser = app.CreateBrowser();
        browser.DefaultRequestHeaders.Add("X-Forwarded-For", clientIp);
        return browser;
    }

    public static async Task<HttpResponseMessage> TryAsync(HttpClient browser, string email, string password)
    {
        var fields = HiddenFields(Form(await browser.GetStringAsync("Account/Login"), "Input.Email"));
        fields["Input.Email"] = email;
        fields["Input.Password"] = password;
        return await PostAsync(browser, "Account/Login", fields);
    }

    /// <summary>Five wrong passwords, then the right one: true when that is refused and the account has a lockout end.</summary>
    public static async Task<bool> IsLockedAfterWrongPasswordsAsync(CarRentalWebFactory app, string email, string password, string clientIp)
    {
        using var browser = Browser(app, clientIp);
        for (var i = 0; i < LockoutAfter; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await TryAsync(browser, email, "wrong")).StatusCode); // the form again
        }

        var last = await TryAsync(browser, email, password);
        await using var db = await app.DbAsync();
        var locked = await db.Users.Where(u => u.Email == email).Select(u => u.LockoutEnd != null).SingleAsync();
        Assert.Equal(locked ? HttpStatusCode.OK : HttpStatusCode.Redirect, last.StatusCode);
        return locked;
    }
}
