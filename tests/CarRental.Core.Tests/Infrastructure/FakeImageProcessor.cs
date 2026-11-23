using System.Collections.Concurrent;
using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Fleet;

namespace CarRental.Core.Tests.Infrastructure;

/// <summary>Returns a tiny "webp" per call and records the requested sizes. Fails when <see cref="Fail"/> is set.</summary>
public sealed class FakeImageProcessor : IImageProcessor
{
    public ConcurrentQueue<int> RequestedSizes { get; } = new();

    public bool Fail { get; set; }

    public Task<Result<byte[]>> ToWebpAsync(Stream input, int maxDimension, CancellationToken cancellationToken = default)
    {
        RequestedSizes.Enqueue(maxDimension);
        return Task.FromResult(Fail
            ? Result<byte[]>.Failure(UploadErrors.InvalidImage)
            : Result<byte[]>.Success([.. "RIFF\0\0\0\0WEBP"u8, (byte)(maxDimension % 256)]));
    }
}
