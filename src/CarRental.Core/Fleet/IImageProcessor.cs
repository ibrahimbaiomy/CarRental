using CarRental.Core.Common;

namespace CarRental.Core.Fleet;

/// <summary>
/// Re-encodes public images (D17): applies the camera orientation, scales down to fit
/// <c>maxDimension</c> (never up), and encodes webp, which drops EXIF/GPS metadata.
/// Implemented in CarRental.Web with SkiaSharp.
/// </summary>
public interface IImageProcessor
{
    /// <returns>The webp bytes, or <c>Upload.InvalidImage</c> when the image cannot be decoded or is too large in pixels.</returns>
    Task<Result<byte[]>> ToWebpAsync(Stream input, int maxDimension, CancellationToken cancellationToken = default);
}

public static class ImageSizes
{
    public const int CarImageMax = 1600;
    public const int CarThumbnailMax = 400;
    public const int LogoMax = 600;
}
