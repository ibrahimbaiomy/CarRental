using CarRental.Web.Infrastructure.Security;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;

namespace CarRental.Web.Tests.Notifications;

// App:PublicBaseUrl is required outside Development as an absolute https URL (links and the logo in emails).
public class PublicBaseUrlTests
{
    [Theory]
    [InlineData("https://cars.example.com/", false, false)]
    [InlineData("https://cars.example.com/app", false, false)]
    [InlineData(null, false, true)]
    [InlineData("  ", false, true)]
    [InlineData("http://cars.example.com/", false, true)]   // not https
    [InlineData("cars.example.com", false, true)]           // not absolute
    [InlineData("/relative", false, true)]
    [InlineData("https://cars.example.com/?a=1", false, true)]
    [InlineData(null, true, false)]                          // Development: links come from the request
    [InlineData("http://localhost:5000/", true, true)]       // set in Development: still checked
    public void The_public_base_url_must_be_an_absolute_https_url_outside_development(string? value, bool development, bool refused)
    {
        var message = PublicBaseUrlSetup.Refusal(value, development);

        Assert.Equal(refused, message is not null);
        if (refused)
        {
            Assert.Contains(PublicBaseUrlSetup.ConfigKey, message);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://cars.example.com/")]
    public void A_deployment_without_a_valid_public_base_url_stops_at_startup_with_the_reason(string value)
    {
        using var app = new PublicBaseUrlFactory(value);

        var error = Assert.ThrowsAny<Exception>(() => app.Server);

        Assert.Contains(Chain(error), e => e is InvalidOperationException && e.Message.StartsWith(PublicBaseUrlSetup.ConfigKey, StringComparison.Ordinal));
    }

    private static IEnumerable<Exception> Chain(Exception error)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            yield return e;
        }
    }

    private sealed class PublicBaseUrlFactory : CarRentalWebFactory
    {
        private readonly string _value;

        public PublicBaseUrlFactory(string value) => _value = value;

        protected override void AddSettings(IWebHostBuilder builder) => builder.UseSetting(PublicBaseUrlSetup.ConfigKey, _value);
    }
}
