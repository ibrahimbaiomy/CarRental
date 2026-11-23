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

    private static string Absolute(string path, string contentRoot) =>
        Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(contentRoot, path));
}

public static class StorageSetup
{
    public const string PublicRequestPath = "/media";

    public static IServiceCollection AddAppStorage(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var paths = StoragePathsOptions.From(configuration, environment);
        Directory.CreateDirectory(paths.PublicRoot);
        Directory.CreateDirectory(paths.PrivateRoot);
        Directory.CreateDirectory(paths.KeysPath);

        services.AddSingleton(paths);
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<CarRental.Core.Fleet.IImageProcessor, SkiaImageProcessor>();
        services.AddSingleton<FileTokenService>();
        services.Configure<UploadOptions>(configuration.GetSection(UploadOptions.SectionName));

        // D18: keys survive restarts so login cookies and file tokens stay valid.
        var dataProtection = services.AddDataProtection()
            .SetApplicationName("CarRental")
            .PersistKeysToFileSystem(new DirectoryInfo(paths.KeysPath));
        if (OperatingSystem.IsWindows())
        {
            // Keys encrypted at rest with the machine/user DPAPI on Windows hosts.
            dataProtection.ProtectKeysWithDpapi();
        }

        return services;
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
