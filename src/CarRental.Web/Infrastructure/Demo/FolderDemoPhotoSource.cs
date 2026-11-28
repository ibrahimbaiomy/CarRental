using CarRental.Core.Demo;
using SkiaSharp;

namespace CarRental.Web.Infrastructure.Demo;

/// <summary>
/// Demo car photos from <c>Demo:PhotosPath</c> (default <c>seed/demo-photos</c> at the repository root): one
/// subfolder per car, every jpg/png/webp in it is a photo. When no subfolder holds a photo, each car gets one
/// drawn placeholder instead (D53). The photos still go through the normal upload pipeline.
/// </summary>
public sealed class FolderDemoPhotoSource : IDemoPhotoSource
{
    public const string PathKey = "Demo:PhotosPath";
    private const string DefaultPath = "../../seed/demo-photos";
    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".webp"];

    private readonly string _root;
    private readonly ILogger<FolderDemoPhotoSource> _logger;

    public FolderDemoPhotoSource(IConfiguration configuration, IHostEnvironment environment, ILogger<FolderDemoPhotoSource> logger)
    {
        var path = configuration[PathKey] ?? DefaultPath;
        _root = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(environment.ContentRootPath, path));
        _logger = logger;
    }

    public IReadOnlyList<DemoCarFolder> Load(IReadOnlyList<string> placeholderNames)
    {
        var folders = Directory.Exists(_root)
            ? Directory.GetDirectories(_root)
                .Select(dir => new DemoCarFolder(
                    Path.GetFileName(dir),
                    Directory.GetFiles(dir)
                        .Where(f => Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                        .Select(f => new DemoPhoto(Path.GetFileName(f), () => File.OpenRead(f)))
                        .ToList()))
                .Where(f => f.Photos.Count > 0)
                .ToList()
            : [];

        if (folders.Count > 0)
        {
            return folders;
        }

        _logger.LogInformation("No demo car photos in {Path}; drawing placeholders", _root);
        return placeholderNames
            .Select((name, i) => new DemoCarFolder(name, [new DemoPhoto("placeholder.png", () => new MemoryStream(Placeholder(name, i)))]))
            .ToList();
    }

    /// <summary>A plain 1600×1000 card: coloured background, a simple car outline and the folder name.</summary>
    internal static byte[] Placeholder(string name, int index)
    {
        const int width = 1600;
        const int height = 1000;
        var hue = index * 47 % 360;

        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        using (var background = new SKPaint())
        {
            background.Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0), new SKPoint(width, height),
                [SKColor.FromHsl(hue, 45, 35), SKColor.FromHsl((hue + 30) % 360, 50, 18)],
                SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, width, height, background);
        }

        using var shape = new SKPaint { Color = SKColors.White.WithAlpha(220), IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(330, 430, 1270, 620), 60, 60, shape);
        canvas.DrawRoundRect(new SKRect(530, 320, 1030, 470), 70, 70, shape);
        using var wheel = new SKPaint { Color = SKColor.FromHsl(hue, 30, 15), IsAntialias = true };
        canvas.DrawCircle(520, 630, 85, wheel);
        canvas.DrawCircle(1080, 630, 85, wheel);

        using var font = new SKFont(SKTypeface.Default, 84);
        using var text = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawText(name.Replace('_', ' ').Replace('-', ' '), width / 2f, 860, SKTextAlign.Center, font, text);

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
