using Microsoft.AspNetCore.Components.Forms;

namespace CarRental.Web.Components.Shared;

public static class BrowserFiles
{
    /// <summary>
    /// Copies a picked file into a seekable buffer (services read the signature first). Returns null when
    /// the file is larger than <paramref name="maxBytes"/>.
    /// </summary>
    public static async Task<MemoryStream?> ReadAsync(IBrowserFile file, long maxBytes)
    {
        if (file.Size > maxBytes)
        {
            return null;
        }

        await using var source = file.OpenReadStream(maxBytes);
        var buffer = new MemoryStream();
        await source.CopyToAsync(buffer);
        buffer.Position = 0;
        return buffer;
    }

    /// <summary>"12 KB", "1.4 MB" in the current culture.</summary>
    public static string FormatSize(long bytes) =>
        bytes < 1024 * 1024
            ? $"{Math.Max(1, bytes / 1024):N0} KB"
            : $"{bytes / 1024d / 1024d:N1} MB";
}
