using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Demo;
using CarRental.Web.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Web.Infrastructure.Demo;

/// <summary>
/// <c>Demo:ResetDaily</c> (D53): every night at <c>Demo:ResetTime</c> (company-local "HH:mm", default 03:00)
/// the public demo goes back to its seeded state: the database is dropped and recreated from the migrations,
/// the uploaded files are emptied and the startup seed runs again. Refuses any database the demo seed did not fill.
/// </summary>
public sealed class DemoResetWorker : BackgroundService
{
    public const string TimeKey = "Demo:ResetTime";

    private readonly IServiceProvider _services;
    private readonly IHostEnvironment _environment;
    private readonly IClock _clock;
    private readonly StoragePathsOptions _paths;
    private readonly ILogger<DemoResetWorker> _logger;
    private readonly TimeOnly _at;

    public DemoResetWorker(
        IServiceProvider services,
        IConfiguration configuration,
        IHostEnvironment environment,
        IClock clock,
        StoragePathsOptions paths,
        ILogger<DemoResetWorker> logger)
    {
        _services = services;
        _environment = environment;
        _clock = clock;
        _paths = paths;
        _logger = logger;
        _at = TimeOnly.TryParse(configuration[TimeKey], System.Globalization.CultureInfo.InvariantCulture, out var at) ? at : new TimeOnly(3, 0);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var now = _clock.UtcNow;
            try
            {
                await Task.Delay(NextRun(_clock, _at, now) - now, stoppingToken);
                await ResetAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Demo reset failed");
            }
        }
    }

    /// <summary>The next company-local <paramref name="at"/> after <paramref name="now"/>.</summary>
    internal static DateTimeOffset NextRun(IClock clock, TimeOnly at, DateTimeOffset now)
    {
        var day = DateOnly.FromDateTime(clock.ToLocal(now).DateTime);
        for (var i = 0; ; i++)
        {
            var local = day.AddDays(i).ToDateTime(at);
            var utc = clock.ToUtc(local);
            utc = utc.IsSuccess ? utc : clock.ToUtc(local.AddHours(1)); // a time in a DST gap moves on an hour
            if (utc.IsSuccess && utc.Value > now)
            {
                return utc.Value;
            }
        }
    }

    private async Task ResetAsync(CancellationToken cancellationToken)
    {
        await using (var scope = _services.CreateAsyncScope())
        {
            await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(cancellationToken);
            if (!await DemoSeeder.IsDemoDatabaseAsync(db, cancellationToken))
            {
                _logger.LogWarning("Demo reset skipped: the database was not filled by the demo seed");
                return;
            }

            if (!await CanCreateDatabaseAsync(db, cancellationToken))
            {
                // Shared hosting (D73): the login may drop its database but could not create it again.
                _logger.LogWarning("Demo reset skipped: the SQL login cannot create databases. Turn {Flag} off on this host", DemoSeeder.ResetFlag);
                return;
            }

            _logger.LogInformation("Demo reset: recreating the database");
            await db.Database.EnsureDeletedAsync(cancellationToken);
            await db.Database.MigrateAsync(cancellationToken);
        }

        Empty(_paths.PublicRoot);
        Empty(_paths.PrivateRoot);
        await StartupTasks.SeedAsync(_services, _environment.IsDevelopment(), cancellationToken);
        _logger.LogInformation("Demo reset done");
    }

    /// <summary>True when the login could create the database again after it is dropped (dbcreator or sysadmin).</summary>
    internal static async Task<bool> CanCreateDatabaseAsync(AppDbContext db, CancellationToken cancellationToken = default) =>
        await db.Database.SqlQueryRaw<int>(
            "SELECT CASE WHEN HAS_PERMS_BY_NAME(NULL, NULL, 'CREATE ANY DATABASE') = 1 OR IS_SRVROLEMEMBER('dbcreator') = 1 THEN 1 ELSE 0 END AS [Value]")
            .SingleAsync(cancellationToken) == 1;

    /// <summary>Removes the demo's uploaded files; the data protection keys live elsewhere and stay.</summary>
    private void Empty(string root)
    {
        if (!Directory.Exists(root) || PathsEqual(root, _paths.KeysPath))
        {
            return;
        }

        foreach (var dir in Directory.GetDirectories(root))
        {
            Directory.Delete(dir, recursive: true);
        }

        foreach (var file in Directory.GetFiles(root))
        {
            File.Delete(file);
        }
    }

    private static bool PathsEqual(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);
}
