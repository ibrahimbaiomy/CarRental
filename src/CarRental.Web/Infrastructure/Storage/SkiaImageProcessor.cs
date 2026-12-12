using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using SkiaSharp;

namespace CarRental.Web.Infrastructure.Storage;

/// <summary>
/// <see cref="IImageProcessor"/> with SkiaSharp (MIT, D17). Decodes, applies the EXIF orientation,
/// scales down to fit the bounding box (never up) and encodes webp. Re-encoding from pixels drops all
/// metadata (EXIF, GPS, ICC comments).
/// </summary>
public sealed class SkiaImageProcessor : IImageProcessor
{
    /// <summary>Rejects decompression bombs before allocating pixels.</summary>
    private const long MaxPixels = 40_000_000;
    private const int WebpQuality = 82;

    public async Task<Result<WebpImage>> ToWebpAsync(Stream input, int maxDimension, CancellationToken cancellationToken = default)
    {
        // Skia needs the whole image; uploads are bounded by the upload size limit.
        using var buffer = new MemoryStream();
        if (input.CanSeek)
        {
            input.Position = 0;
        }

        await input.CopyToAsync(buffer, cancellationToken);
        buffer.Position = 0;

        return Process(buffer, maxDimension);
    }

    private static Result<WebpImage> Process(Stream data, int maxDimension)
    {
        using var codec = SKCodec.Create(data);
        if (codec is null || (long)codec.Info.Width * codec.Info.Height > MaxPixels)
        {
            return Result<WebpImage>.Failure(UploadErrors.InvalidImage);
        }

        using var decoded = SKBitmap.Decode(codec);
        if (decoded is null)
        {
            return Result<WebpImage>.Failure(UploadErrors.InvalidImage);
        }

        using var oriented = ApplyOrientation(decoded, codec.EncodedOrigin);
        var source = oriented ?? decoded;

        var scale = Math.Min(1.0, (double)maxDimension / Math.Max(source.Width, source.Height));
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));

        using var resized = scale < 1.0
            ? source.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKCubicResampler.Mitchell))
            : null;
        using var image = SKImage.FromBitmap(resized ?? source);
        using var encoded = image.Encode(SKEncodedImageFormat.Webp, WebpQuality);

        return encoded is null
            ? Result<WebpImage>.Failure(UploadErrors.InvalidImage)
            : new WebpImage(encoded.ToArray(), width, height);
    }

    /// <summary>Rotates/flips pixels to match the camera orientation, since the EXIF tag is dropped.</summary>
    private static SKBitmap? ApplyOrientation(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
        {
            return null;
        }

        float w = bitmap.Width;
        float h = bitmap.Height;

        // x' = scaleX*x + skewX*y + transX ; y' = skewY*x + scaleY*y + transY (EXIF orientations 2-8).
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),     // 2: mirror horizontally
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1), // 3: rotate 180
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),   // 4: mirror vertically
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),       // 5: transpose
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),     // 6: rotate 90 clockwise
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1), // 7: transverse
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),   // 8: rotate 90 counter-clockwise
            _ => SKMatrix.Identity,
        };

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(swap ? bitmap.Height : bitmap.Width, swap ? bitmap.Width : bitmap.Height);
        using var canvas = new SKCanvas(result);
        canvas.SetMatrix(matrix);
        using var sourceImage = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(sourceImage, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
        canvas.Flush();
        return result;
    }
}
