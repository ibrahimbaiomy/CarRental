using CarRental.Core.Bookings;
using CarRental.Core.Demo;
using CarRental.Web.Infrastructure.Demo;
using CarRental.Web.Tests.Infrastructure;
using CarRental.Web.Infrastructure.Payments;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Web.Tests.Demo;

/// <summary>The real app with <c>Demo:Seed</c> on and an empty photo folder (drawn placeholders).</summary>
public class DemoWebFactory : CarRentalWebFactory
{
    /// <summary>The demo migrates at startup by itself (D38, D53).</summary>
    protected override bool MigrateBeforeStart => false;

    protected override void AddSettings(IWebHostBuilder builder)
    {
        var photos = Directory.CreateDirectory(Path.Combine(DataRoot, "demo-photos")).FullName;
        builder.UseSetting(DemoSeeder.SeedFlag, "true");
        builder.UseSetting(DemoSeeder.PasswordKey, "Demo-Passw0rd");
        builder.UseSetting(FolderDemoPhotoSource.PathKey, photos);
        builder.UseSetting("Payments:Gateway", "Fake"); // allowed: the seed marks this database as the demo one

        // The fake checkout sends its webhook over HTTP to the app itself: here the in-memory server.
        builder.ConfigureTestServices(services => services.AddHttpClient(FakeWebhookSender.ClientName)
            .ConfigurePrimaryHttpMessageHandler(sp => ((TestServer)sp.GetRequiredService<IServer>()).CreateHandler()));
    }
}

// D53: the startup seed runs through the web host's own wiring (demo time, acting user, photos, SkiaSharp, disk).
public class DemoSeedTests : IClassFixture<DemoWebFactory>
{
    private readonly DemoWebFactory _app;

    public DemoSeedTests(DemoWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task Startup_seeds_the_demo_and_the_public_pages_show_its_cars_and_photos()
    {
        await using var db = await _app.DbAsync();
        Assert.True(await DemoSeeder.IsDemoDatabaseAsync(db));
        Assert.Equal(Enum.GetValues<BookingStatus>().Length, await db.Bookings.Select(b => b.Status).Distinct().CountAsync());
        Assert.True(await db.Bookings.MinAsync(b => b.CreatedAt) < _app.Clock.UtcNow.AddDays(-40));

        var thumbnails = await db.CarImages.Select(i => i.ThumbnailPath).ToListAsync();
        Assert.Equal(8, thumbnails.Count);

        var browser = _app.CreateBrowser();
        var cars = await browser.GetStringAsync("cars");
        Assert.Contains("Corolla", cars, StringComparison.Ordinal);
        Assert.Contains(thumbnails[0], cars, StringComparison.Ordinal);

        var image = await browser.GetAsync($"media/{thumbnails[0]}");
        Assert.Equal("image/webp", image.Content.Headers.ContentType?.MediaType);

        // D64: four demo cars are featured, so the home page shows the Featured section.
        Assert.Equal(4, await db.Cars.CountAsync(c => c.IsFeatured && c.Images.Any(i => i.IsPrimary)));
        Assert.Contains("data-home-section=\"home-featured\"", await browser.GetStringAsync(""), StringComparison.Ordinal);
    }
}
