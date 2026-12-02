using System.Net;
using CarRental.Web.Infrastructure.Security;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CarRental.Web.Tests.Public;

/// <summary>Security headers on every kind of response (D18), from the app itself, not only from the proxy.</summary>
public class SecurityHeadersTests : IClassFixture<CarRentalWebFactory>
{
    private readonly CarRentalWebFactory _app;

    public SecurityHeadersTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Theory]
    [InlineData("cars", HttpStatusCode.OK)]                  // Static SSR page
    [InlineData("Account/Login", HttpStatusCode.OK)]         // account form
    [InlineData("favicon.png", HttpStatusCode.OK)]           // static asset
    [InlineData("no-such-page", HttpStatusCode.NotFound)]    // re-executed status page
    [InlineData("files/not-a-token", HttpStatusCode.Unauthorized)] // private files need sign-in
    public async Task Every_response_has_nosniff_frame_ancestors_and_referrer_policy(string path, HttpStatusCode status)
    {
        var browser = _app.CreateBrowser();
        using var response = await browser.GetAsync(path);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal("nosniff", Single(response, "X-Content-Type-Options"));
        Assert.Equal("frame-ancestors 'self'", Single(response, "Content-Security-Policy"));
        Assert.Equal("SAMEORIGIN", Single(response, "X-Frame-Options"));
        Assert.Equal("strict-origin-when-cross-origin", Single(response, "Referrer-Policy"));
    }

    [Fact]
    public void Hsts_lasts_a_year_without_subdomains_or_preload()
    {
        // Browsers only get HSTS over https on a real host name (never localhost), so the options are checked here;
        // the header itself was seen through Caddy in the deployment check (D61).
        var options = _app.Services.GetRequiredService<IOptions<HstsOptions>>().Value;
        Assert.Equal(SecurityHeaders.HstsMaxAge, options.MaxAge);
        Assert.Equal(TimeSpan.FromDays(365), options.MaxAge);
        Assert.False(options.IncludeSubDomains);
        Assert.False(options.Preload);
    }

    private static string Single(HttpResponseMessage response, string name)
    {
        var values = response.Headers.TryGetValues(name, out var h) ? h
            : response.Content.Headers.TryGetValues(name, out var c) ? c
            : [];
        return Assert.Single(values);
    }
}
