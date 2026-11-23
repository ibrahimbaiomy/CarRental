using CarRental.Web.Infrastructure.Storage;

namespace CarRental.Web.Components.Shared;

/// <summary>Base-relative URL of a public stored file (car images, logo) served at /media (D17).</summary>
public static class MediaUrl
{
    public static string For(string? path) =>
        string.IsNullOrEmpty(path) ? string.Empty : StorageSetup.PublicRequestPath.TrimStart('/') + "/" + path;
}
