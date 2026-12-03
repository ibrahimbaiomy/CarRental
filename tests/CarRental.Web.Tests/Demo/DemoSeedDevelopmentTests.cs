using CarRental.Core.Demo;
using CarRental.Core.Notifications;
using CarRental.Web.Infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace CarRental.Web.Tests.Demo;

/// <summary>
/// The demo as `./scripts/e2e.ps1 -Demo` runs it before the fix: Development, `App:PublicBaseUrl` empty, launched on
/// the "https" profile's addresses. The startup seed has no HTTP request.
/// </summary>
public sealed class DevelopmentDemoWebFactory : DemoWebFactory
{
    public const string LaunchUrls = "https://localhost:7059;http://localhost:5248";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseEnvironment(Environments.Development);
        builder.UseSetting("App:PublicBaseUrl", string.Empty);
        builder.UseSetting("urls", LaunchUrls);
    }
}

/// <summary>
/// `./scripts/e2e.ps1 -Demo` crashed at startup: the demo seed registers customers, which writes confirmation emails,
/// and the real <see cref="AccountLinkBuilder"/> had neither `App:PublicBaseUrl` (empty in Development) nor a request.
/// The existing demo tests missed it: the Core demo fixture uses `TestAccountLinkBuilder` (a fixed base URL), and the
/// web demo factory runs in "Testing" with `App:PublicBaseUrl` set, so none ran the real builder without a base URL
/// and a request, and none in Development. Now Development falls back to the app's own https address (D18).
/// </summary>
public class DemoSeedDevelopmentTests
{
    private const string LaunchUrls = DevelopmentDemoWebFactory.LaunchUrls;

    [Fact]
    public async Task The_demo_seed_runs_at_startup_in_Development_without_a_public_address()
    {
        var app = new DevelopmentDemoWebFactory();
        var lifetime = (IAsyncLifetime)app;
        try
        {
            await lifetime.InitializeAsync(); // starts the host: migrations and the demo seed, no request

            // The factory's settings win over the developer's user-secrets: its own throwaway database, no public address.
            var configuration = app.Services.GetRequiredService<IConfiguration>();
            Assert.Equal(app.ConnectionString, configuration.GetConnectionString("DefaultConnection"));
            Assert.True(string.IsNullOrEmpty(configuration["App:PublicBaseUrl"]));
            Assert.True(app.Services.GetRequiredService<IHostEnvironment>().IsDevelopment());

            await using var db = await app.DbAsync();
            Assert.True(await DemoSeeder.IsDemoDatabaseAsync(db));

            // The renters' confirmation links point at the app's own https address.
            var confirmations = await db.Notifications
                .Where(n => n.TemplateKey == NotificationTemplateKeys.ConfirmEmail)
                .Select(n => n.Body)
                .ToListAsync();
            Assert.NotEmpty(confirmations);
            Assert.All(confirmations, body => Assert.Contains("https://localhost:7059/Account/ConfirmEmail?userId=", body, StringComparison.Ordinal));
        }
        finally
        {
            await lifetime.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("https://localhost:7059;http://localhost:5248", null, "https://localhost:7059/")]
    [InlineData("http://localhost:5248;https://localhost:7059/", null, "https://localhost:7059/")]
    [InlineData("https://*:8443", null, "https://localhost:8443/")]
    [InlineData("https://+:8443;http://+:8080", null, "https://localhost:8443/")]
    [InlineData("https://[::]:7000", null, "https://localhost:7000/")]
    [InlineData("http://localhost:5248", "7443", "https://localhost:7443/")]   // https port only
    [InlineData(null, "443", "https://localhost/")]
    [InlineData(null, null, "https://localhost/")]
    public void Development_falls_back_to_the_apps_own_https_address(string? urls, string? httpsPorts, string expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["urls"] = urls,
            ["https_ports"] = httpsPorts,
        }).Build();

        Assert.Equal(expected, AccountLinkBuilder.DevelopmentAddress(configuration));
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Production", false)]
    [InlineData("Testing", false)]
    public void Without_a_public_address_or_a_request_only_Development_builds_links(string environment, bool builds)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["urls"] = LaunchUrls,
        }).Build();
        var links = new AccountLinkBuilder(new HttpContextAccessor(), configuration, new Environment(environment));

        if (builds)
        {
            Assert.StartsWith("https://localhost:7059/Account/ResetPassword?code=", links.PasswordReset("abc"), StringComparison.Ordinal);
            Assert.Equal("https://localhost:7059/admin/bookings", links.PageUrl("/admin/bookings"));
        }
        else
        {
            // Outside Development App:PublicBaseUrl is required at startup (D18); without it nothing is guessed.
            Assert.Throws<InvalidOperationException>(() => links.PasswordReset("abc"));
            Assert.Null(links.PageUrl("/admin/bookings"));
        }
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "CarRental.Web";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
