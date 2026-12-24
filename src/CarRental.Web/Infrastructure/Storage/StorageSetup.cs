using CarRental.Core.Attachments;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.FileProviders;

namespace CarRental.Web.Infrastructure.Storage;

/// <summary>
/// Data directory layout (D17, D18, D38). Defaults live under <c>Storage:DataRoot</c> (default "App_Data"
/// next to the app). All three folders must be backed up with the database.
/// </summary>
public sealed class StoragePathsOptions
{
    public string PublicRoot { get; init; } = string.Empty;

    public string PrivateRoot { get; init; } = string.Empty;

    public string KeysPath { get; init; } = string.Empty;

    public static StoragePathsOptions From(IConfiguration configuration, IHostEnvironment environment)
    {
        var dataRoot = Absolute(configuration["Storage:DataRoot"] ?? "App_Data", environment.ContentRootPath);
        return new StoragePathsOptions
        {
            PublicRoot = Absolute(configuration["Storage:PublicRoot"] ?? Path.Combine(dataRoot, "public"), environment.ContentRootPath),
            PrivateRoot = Absolute(configuration["Storage:PrivateRoot"] ?? Path.Combine(dataRoot, "private"), environment.ContentRootPath),
            KeysPath = Absolute(configuration["DataProtection:KeysPath"] ?? Path.Combine(dataRoot, "keys"), environment.ContentRootPath),
        };
    }

    /// <summary>
    /// Why these folders cannot be used, or null. Uploads and keys must never be under the web root, where files are
    /// served to anyone (D17).
    /// </summary>
    public string? Refusal(string webRoot)
    {
        var served = new[] { PublicRoot, PrivateRoot, KeysPath }.FirstOrDefault(p => IsInside(p, webRoot));
        return served is null
            ? null
            : $"The data folder '{served}' is inside the web root '{webRoot}', where its files would be public. " +
              "Set Storage:DataRoot (or Storage:PublicRoot, Storage:PrivateRoot, DataProtection:KeysPath) to a folder outside it.";
    }

    /// <summary>True when a redeploy that removes extra files from the app folder would delete uploads or keys (D73).</summary>
    public bool IsInAppFolder(string contentRoot) =>
        new[] { PublicRoot, PrivateRoot, KeysPath }.Any(p => IsInside(p, contentRoot));

    private static bool IsInside(string path, string folder)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(folder), Path.GetFullPath(path));
        return relative == "."
            || (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    private static string Absolute(string path, string contentRoot) =>
        Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(contentRoot, path));
}

public static class StorageSetup
{
    public const string PublicRequestPath = "/media";

    /// <summary>False keeps the key files readable by any account that can read the folder (D73).</summary>
    public const string UseDpapiKey = "DataProtection:UseDpapi";

    public static IServiceCollection AddAppStorage(this IServiceCollection services, IConfiguration configuration, IWebHostEnvironment environment)
    {
        var paths = StoragePathsOptions.From(configuration, environment);
        var webRoot = string.IsNullOrEmpty(environment.WebRootPath) ? Path.Combine(environment.ContentRootPath, "wwwroot") : environment.WebRootPath;
        if (paths.Refusal(webRoot) is { } refusal)
        {
            throw new InvalidOperationException(refusal);
        }

        EnsureWritable(paths.PublicRoot);
        EnsureWritable(paths.PrivateRoot);
        EnsureWritable(paths.KeysPath);
        if (!environment.IsDevelopment() && paths.IsInAppFolder(environment.ContentRootPath))
        {
            Serilog.Log.Warning("Uploads or Data Protection keys are inside the app folder {AppFolder}: a redeploy that removes extra files deletes them. Set Storage:DataRoot to a folder outside it (D73)", environment.ContentRootPath);
        }

        services.AddSingleton(paths);
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<CarRental.Core.Fleet.IImageProcessor, SkiaImageProcessor>();
        services.AddSingleton<FileTokenService>();
        services.Configure<UploadOptions>(configuration.GetSection(UploadOptions.SectionName));

        // D18: keys survive restarts so login cookies and file tokens stay valid.
        var dataProtection = services.AddDataProtection()
            .SetApplicationName("CarRental")
            .PersistKeysToFileSystem(new DirectoryInfo(paths.KeysPath));
        if (OperatingSystem.IsWindows() && configuration.GetValue(UseDpapiKey, true))
        {
            // Encrypted at rest for the current Windows account. Off on shared IIS (D73): there DPAPI depends on the app
            // pool loading a user profile, and the keys could not be read after a move to another server.
            dataProtection.ProtectKeysWithDpapi();
        }

        return services;
    }

    /// <summary>Creates the folder and writes to it once, so a missing permission stops startup and not the first upload.</summary>
    private static void EnsureWritable(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".write-test-{Guid.NewGuid():N}");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"The data folder '{folder}' is not writable by the app. Give the app's account write permission, or set Storage:DataRoot to a folder it can write to (D17).", ex);
        }
    }

    /// <summary>Public files (car images, logo) served directly at /media with Guid names (D17).</summary>
    public static WebApplication UsePublicMedia(this WebApplication app)
    {
        var paths = app.Services.GetRequiredService<StoragePathsOptions>();
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(paths.PublicRoot),
            RequestPath = PublicRequestPath,
            ServeUnknownFileTypes = false,
            OnPrepareResponse = context =>
            {
                context.Context.Response.Headers.XContentTypeOptions = "nosniff";
                // Names are random and never reused: safe to cache for a long time.
                context.Context.Response.Headers.CacheControl = "public, max-age=2592000, immutable";
            },
        });

        return app;
    }
}
