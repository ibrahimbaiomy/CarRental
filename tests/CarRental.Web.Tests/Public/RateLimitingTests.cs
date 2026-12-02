using System.Net;
using CarRental.Web.Infrastructure.Security;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;

namespace CarRental.Web.Tests.Public;

/// <summary>
/// The app as deployed behind Caddy (D61): forwarded headers on (<c>ASPNETCORE_FORWARDEDHEADERS_ENABLED</c>) and a
/// small account-form limit, so the tests stay quick.
/// </summary>
public sealed class ProxiedWebFactory : CarRentalWebFactory
{
    public const int Limit = 3;

    protected override void AddSettings(IWebHostBuilder builder)
    {
        builder.UseSetting("FORWARDEDHEADERS_ENABLED", "true");
        builder.UseSetting("RateLimiting:AccountForms:PermitLimit", Limit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("RateLimiting:AccountForms:WindowSeconds", "600");
    }
}

/// <summary>Rate limiting of the account forms (D18): POSTs only, per client IP and page, the real IP behind the proxy.</summary>
public class RateLimitingTests : IClassFixture<ProxiedWebFactory>
{
    private readonly ProxiedWebFactory _app;

    public RateLimitingTests(ProxiedWebFactory app)
    {
        _app = app;
    }

    [Theory]
    [InlineData("Account/Login")]
    [InlineData("Account/Register")]
    [InlineData("Account/ForgotPassword")]
    [InlineData("Account/ResendEmailConfirmation")]
    [InlineData("Account/ResetPassword")]
    public async Task Each_account_form_is_limited_per_client_ip_and_page(string page)
    {
        // A different client address per page keeps the cases apart.
        var clientA = $"203.0.113.{10 + page.Length}";
        var clientB = $"198.51.100.{10 + page.Length}";

        for (var i = 0; i < ProxiedWebFactory.Limit; i++)
        {
            Assert.False(IsLimited(await PostAsync(page, clientA)), $"post {i + 1} of {page} was limited");
        }

        var limited = await PostAsync(page, clientA);
        Assert.True(IsLimited(limited));
        Assert.Equal($"/{page}?{RateLimitPolicies.RejectedQueryFlag}=1", limited.Headers.Location!.OriginalString);

        // Another visitor is not affected: the app sees the forwarded client IP, not the proxy's.
        Assert.False(IsLimited(await PostAsync(page, clientB)));

        // Page views are never limited.
        using var browser = _app.CreateBrowser();
        using var get = new HttpRequestMessage(HttpMethod.Get, page);
        get.Headers.Add("X-Forwarded-For", clientA);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(get)).StatusCode);
    }

    [Fact]
    public async Task The_limit_is_per_page()
    {
        const string client = "203.0.113.200";
        for (var i = 0; i <= ProxiedWebFactory.Limit; i++)
        {
            await PostAsync("Account/Login", client);
        }

        Assert.True(IsLimited(await PostAsync("Account/Login", client)));
        Assert.False(IsLimited(await PostAsync("Account/ForgotPassword", client)));
    }

    private async Task<HttpResponseMessage> PostAsync(string page, string clientIp)
    {
        using var browser = _app.CreateBrowser();
        using var request = new HttpRequestMessage(HttpMethod.Post, page)
        {
            // No antiforgery token: the form is refused afterwards, but the limiter counts the post first.
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["Input.Email"] = "nobody@example.com" }),
        };
        request.Headers.Add("X-Forwarded-For", clientIp);
        return await browser.SendAsync(request);
    }

    private static bool IsLimited(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.SeeOther
        && response.Headers.Location?.OriginalString.Contains($"{RateLimitPolicies.RejectedQueryFlag}=1", StringComparison.Ordinal) == true;
}
