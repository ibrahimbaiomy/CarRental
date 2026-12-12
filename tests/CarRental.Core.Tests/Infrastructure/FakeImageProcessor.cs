using System.Collections.Concurrent;
using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Fleet;

namespace CarRental.Core.Tests.Infrastructure;

/// <summary>
/// Returns a tiny "webp" per call and records the requested sizes. The "uploaded" picture is
/// <see cref="SourceWidth"/> × <see cref="SourceHeight"/>, scaled down (never up) like the real processor.
/// Fails when <see cref="Fail"/> is set.
/// </summary>
public sealed class FakeImageProcessor : IImageProcessor
{
    public ConcurrentQueue<int> RequestedSizes { get; } = new();

    public bool Fail { get; set; }

    public int SourceWidth { get; set; } = 1600;

    public int SourceHeight { get; set; } = 1200;

    public Task<Result<WebpImage>> ToWebpAsync(Stream input, int maxDimension, CancellationToken cancellationToken = default)
    {
        RequestedSizes.Enqueue(maxDimension);
        if (Fail)
        {
            return Task.FromResult(Result<WebpImage>.Failure(UploadErrors.InvalidImage));
        }

        var scale = Math.Min(1.0, (double)maxDimension / Math.Max(SourceWidth, SourceHeight));
        var image = new WebpImage([.. "RIFF\0\0\0\0WEBP"u8, (byte)(maxDimension % 256)],
            (int)Math.Round(SourceWidth * scale), (int)Math.Round(SourceHeight * scale));
        return Task.FromResult(Result<WebpImage>.Success(image));
    }
}
