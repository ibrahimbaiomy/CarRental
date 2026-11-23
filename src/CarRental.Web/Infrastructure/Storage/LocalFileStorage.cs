using CarRental.Core.Attachments;

namespace CarRental.Web.Infrastructure.Storage;

/// <summary>
/// <see cref="IFileStorage"/> on the local disk (D6, D17). Files go to "yyyy/MM/{guid}{ext}" under the
/// area root. Paths read back are checked against traversal and must resolve inside the root.
/// </summary>
public sealed class LocalFileStorage : IFileStorage
{
    private readonly StoragePathsOptions _paths;
    private readonly TimeProvider _timeProvider;

    public LocalFileStorage(StoragePathsOptions paths, TimeProvider timeProvider)
    {
        _paths = paths;
        _timeProvider = timeProvider;
    }

    public async Task<string> SaveAsync(StorageArea area, Stream content, string extension, CancellationToken cancellationToken = default)
    {
        if (extension is not (".jpg" or ".png" or ".webp" or ".pdf"))
        {
            throw new ArgumentException($"Unsupported extension '{extension}'.", nameof(extension));
        }

        var now = _timeProvider.GetUtcNow();
        var relative = $"{now:yyyy}/{now:MM}/{Guid.NewGuid():N}{extension}";
        var fullPath = Resolve(area, relative)!;
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        if (content.CanSeek)
        {
            content.Position = 0;
        }

        await using var file = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await content.CopyToAsync(file, cancellationToken);
        return relative;
    }

    public Task<Stream?> OpenReadAsync(StorageArea area, string relativePath, CancellationToken cancellationToken = default)
    {
        var fullPath = Resolve(area, relativePath);
        if (fullPath is null || !File.Exists(fullPath))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Task.FromResult<Stream?>(stream);
    }

    private string? Resolve(StorageArea area, string relativePath)
    {
        if (!StoragePaths.IsSafeRelative(relativePath))
        {
            return null;
        }

        var root = area == StorageArea.Public ? _paths.PublicRoot : _paths.PrivateRoot;
        var full = Path.GetFullPath(Path.Combine(root, relativePath));
        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return full.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase) ? full : null;
    }
}
