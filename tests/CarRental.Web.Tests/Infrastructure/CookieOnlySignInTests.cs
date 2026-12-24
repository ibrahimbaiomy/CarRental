using CarRental.Core.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CarRental.Web.Tests.Infrastructure;

/// <summary>D73: the user IIS signs in (the host's Basic Authentication prompt) never becomes the app's user.</summary>
public class CookieOnlySignInTests : IClassFixture<CarRentalWebFactory>
{
    private readonly CarRentalWebFactory _app;

    public CookieOnlySignInTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task Iis_does_not_pass_its_user_and_every_default_scheme_is_an_identity_cookie()
    {
        // The test server is not IIS, so this checks the running app's settings, not a real IIS request.
        Assert.False(_app.Services.GetRequiredService<IOptions<IISServerOptions>>().Value.AutomaticAuthentication);
        Assert.False(_app.Services.GetRequiredService<IOptions<IISOptions>>().Value.AutomaticAuthentication);

        var schemes = _app.Services.GetRequiredService<IAuthenticationSchemeProvider>();
        Assert.Equal(IdentityConstants.ApplicationScheme, (await schemes.GetDefaultAuthenticateSchemeAsync())?.Name);
        Assert.Equal(IdentityConstants.ApplicationScheme, (await schemes.GetDefaultChallengeSchemeAsync())?.Name);
        Assert.All(await schemes.GetAllSchemesAsync(), s => Assert.StartsWith("Identity.", s.Name, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_identity_cookie_still_signs_a_user_in()
    {
        var browser = _app.CreateBrowser();
        await HtmlForms.SignInAsync(browser, await _app.StaffAsync(AppRoles.Admin), CarRentalWebFactory.RenterPassword);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await browser.GetAsync("admin")).StatusCode);
    }
}
