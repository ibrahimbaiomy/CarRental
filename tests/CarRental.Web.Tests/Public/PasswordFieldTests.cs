using System.Text.RegularExpressions;
using CarRental.Web.Tests.Infrastructure;

namespace CarRental.Web.Tests.Public;

/// <summary>UI guidelines §7: every password field is left-to-right with a show/hide toggle that never submits.</summary>
public class PasswordFieldTests : IClassFixture<CarRentalWebFactory>
{
    private readonly CarRentalWebFactory _app;

    public PasswordFieldTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Theory]
    [InlineData("Account/Login", 1)]
    [InlineData("Account/Register", 2)]
    [InlineData("Account/ResetPassword?code=abc", 2)]
    public async Task Password_fields_are_ltr_with_a_show_hide_button(string url, int fields)
    {
        var html = await _app.CreateBrowser().GetStringAsync(url);

        var inputs = Regex.Matches(html, "<input[^>]*type=\"password\"[^>]*>");
        Assert.Equal(fields, inputs.Count);
        Assert.All(inputs, i => Assert.Contains("dir=\"ltr\"", i.Value));

        var buttons = Regex.Matches(html, "<button[^>]*data-password-toggle[^>]*>");
        Assert.Equal(fields, buttons.Count);
        Assert.All(buttons, b =>
        {
            Assert.Contains("type=\"button\"", b.Value);
            Assert.Contains("aria-pressed=\"false\"", b.Value);
            Assert.Contains("aria-label=\"", b.Value);
            Assert.DoesNotContain("onclick", b.Value, StringComparison.OrdinalIgnoreCase);
        });
        Assert.Contains("js/password-toggle.", html);
    }
}
