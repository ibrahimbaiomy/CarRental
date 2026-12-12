using CarRental.Core.Common;

namespace CarRental.Core.Fleet;

/// <summary>
/// Re-encodes public images (D17): applies the camera orientation, scales down to fit
/// <c>maxDimension</c> (never up), and encodes webp, which drops EXIF/GPS metadata.
/// Implemented in CarRental.Web with SkiaSharp.
/// </summary>
public interface IImageProcessor
{
    /// <returns>The webp image and its size in pixels, or <c>Upload.InvalidImage</c> when the image cannot be decoded or is too large in pixels.</returns>
    Task<Result<WebpImage>> ToWebpAsync(Stream input, int maxDimension, CancellationToken cancellationToken = default);
}

/// <summary>An encoded webp image and its size in pixels after scaling.</summary>
public sealed record WebpImage(byte[] Bytes, int Width, int Height);

public static class ImageSizes
{
    public const int CarImageMax = 1600;
    public const int CarThumbnailMax = 400;
    public const int LogoMax = 600;

    /// <summary>The home hero image from Settings (D71).</summary>
    public const int HeroImageMax = 2400;
}
