using System.Collections.Concurrent;
using CarRental.Core.Attachments;

namespace CarRental.Core.Tests.Infrastructure;

public sealed class InMemoryFileStorage : IFileStorage
{
    public ConcurrentDictionary<(StorageArea Area, string Path), byte[]> Files { get; } = new();

    public async Task<string> SaveAsync(StorageArea area, Stream content, string extension, CancellationToken cancellationToken = default)
    {
        using var copy = new MemoryStream();
        content.Position = 0;
        await content.CopyToAsync(copy, cancellationToken);
        var path = $"2026/01/{Guid.NewGuid():N}{extension}";
        Files[(area, path)] = copy.ToArray();
        return path;
    }

    public Task<Stream?> OpenReadAsync(StorageArea area, string relativePath, CancellationToken cancellationToken = default) =>
        Task.FromResult<Stream?>(Files.TryGetValue((area, relativePath), out var bytes) ? new MemoryStream(bytes) : null);
}
