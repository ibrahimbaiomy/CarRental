using CarRental.Core.Common;
using CarRental.Core.Settings;
using CarRental.Web.Infrastructure.Demo;
using CarRental.Web.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;

namespace CarRental.Web.Tests.Demo;

// D53: demo photos from seed/demo-photos (placeholders only for an empty folder) and the nightly reset time.
public sealed class DemoInfrastructureTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CarRentalDemoPhotos", Guid.NewGuid().ToString("N"));

    public DemoInfrastructureTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task An_empty_folder_gives_one_drawn_placeholder_per_car_that_the_upload_pipeline_accepts()
    {
        var folders = Source().Load(["Toyota_Corolla", "MG5"]);

        Assert.Equal(["Toyota_Corolla", "MG5"], folders.Select(f => f.Name));
        var photo = Assert.Single(folders[0].Photos);
        await using var content = photo.Open();
        var webp = await new SkiaImageProcessor().ToWebpAsync(content, 1600);
        Assert.True(webp.IsSuccess);
    }

    [Fact]
    public void Car_folders_give_their_image_files_and_an_empty_folder_comes_without_photos()
    {
        var car = Directory.CreateDirectory(Path.Combine(_root, "BMW_320i_2024")).FullName;
        File.WriteAllBytes(Path.Combine(car, "large.jpeg"), Png());
        File.WriteAllBytes(Path.Combine(car, "side.WEBP"), Png());
        File.WriteAllText(Path.Combine(car, "notes.txt"), "not a photo");
        Directory.CreateDirectory(Path.Combine(_root, "Empty_Car"));

        var folders = Source().Load(["Toyota_Corolla"]);

        Assert.Equal(["BMW_320i_2024", "Empty_Car"], folders.Select(f => f.Name).Order(StringComparer.Ordinal));
        Assert.Empty(folders.Single(f => f.Name == "Empty_Car").Photos); // the seed names it in the log and leaves it out
        var folder = folders.Single(f => f.Name == "BMW_320i_2024");
        Assert.Equal(["large.jpeg", "side.WEBP"], folder.Photos.Select(p => p.FileName).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("2026-11-28T00:30:00Z", "2026-11-28T01:00:00Z")] // 02:30 Cairo → 03:00 today
    [InlineData("2026-11-28T02:00:00Z", "2026-11-29T01:00:00Z")] // 04:00 Cairo → 03:00 tomorrow
    [InlineData("2026-11-28T01:00:00Z", "2026-11-29T01:00:00Z")] // exactly 03:00 → tomorrow
    public void The_reset_runs_at_the_next_company_local_reset_time(string now, string expected)
    {
        var clock = new Clock(TimeProvider.System, new CairoSettings());

        var next = DemoResetWorker.NextRun(clock, new TimeOnly(3, 0), DateTimeOffset.Parse(now));

        Assert.Equal(DateTimeOffset.Parse(expected), next);
    }

    private FolderDemoPhotoSource Source() =>
        new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [FolderDemoPhotoSource.PathKey] = _root }).Build(),
            new TestEnvironment(), NullLogger<FolderDemoPhotoSource>.Instance);

    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(4, 4);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private sealed class CairoSettings : IRuntimeSettings
    {
        public string TimeZoneId => "Africa/Cairo";

        public bool LanguageSwitcherVisible => true;

        public string DefaultLanguage => "ar";

        public string? LogoPath => null;

        public BrandTheme BrandTheme => BrandThemes.Default;

        public CompanyContact Contact => CompanyContact.None;

        public string? CompanyName(string language) => null;
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";

        public string ApplicationName { get; set; } = "CarRental.Web";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
