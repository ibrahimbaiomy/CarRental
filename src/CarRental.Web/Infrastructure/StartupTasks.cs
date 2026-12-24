using CarRental.Core.Data;
using CarRental.Core.Data.Seed;
using CarRental.Core.Demo;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using CarRental.Web.Infrastructure.Payments;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Web.Infrastructure;

public static class StartupTasks
{
    /// <summary>Command-line switch of the one-shot migration step: <c>dotnet CarRental.Web.dll --migrate</c> (D38).</summary>
    public const string MigrateArgument = "--migrate";

    public static bool IsMigrateCommand(IEnumerable<string> args) =>
        args.Any(a => string.Equals(a, MigrateArgument, StringComparison.OrdinalIgnoreCase));

    /// <summary>The arguments for the host, without the <see cref="MigrateArgument"/> switch.</summary>
    public static string[] HostArguments(IEnumerable<string> args) =>
        args.Where(a => !string.Equals(a, MigrateArgument, StringComparison.OrdinalIgnoreCase)).ToArray();

    /// <summary>
    /// Development and demo deployments (<c>Demo:Seed</c>, D53: its nightly reset rebuilds the database from the
    /// migrations anyway) migrate at startup. Every other deployment runs the migration step explicitly, after a
    /// backup (D38), and the app refuses to start while migrations are pending.
    /// </summary>
    public static bool MigratesAtStartup(IHostEnvironment environment, IConfiguration configuration) =>
        environment.IsDevelopment() || DemoSeeder.IsEnabled(configuration);

    /// <summary>The one-shot migration step: applies pending migrations and returns. Nothing is seeded, no host starts.</summary>
    public static async Task MigrateOnlyAsync(this WebApplication app)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("CarRental.Migrate");
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
        if (pending.Count == 0)
        {
            logger.LogInformation("Database is up to date; no migrations to apply");
            return;
        }

        logger.LogInformation("Applying {Count} migration(s): {Migrations}", pending.Count, string.Join(", ", pending));
        await db.Database.MigrateAsync();
        logger.LogInformation("Database is up to date");
    }

    /// <summary>Why the app cannot start on this database, or null when it has no pending migrations.</summary>
    public static async Task<string?> PendingMigrationsRefusalAsync(AppDbContext db)
    {
        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
        return pending.Count == 0
            ? null
            : $"The database is not up to date: {pending.Count} migration(s) pending ({string.Join(", ", pending)}). " +
              $"Take a backup, run the migration step (dotnet CarRental.Web.dll {MigrateArgument}; with Docker Compose: " +
              "docker compose run --rm migrate; without a shell on the server: deploy/iis/migrate.sql), then start the app again. Only Development and the demo migrate at startup (D38).";
    }

    /// <summary>
    /// Migrates (Development, demo) or refuses to start while migrations are pending (every other deployment, D38),
    /// then seeds roles, the first Admin and, with <c>Demo:Seed</c>, the demo data (D53), and checks the payment
    /// gateway is allowed here (D34).
    /// </summary>
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        if (!string.IsNullOrWhiteSpace(E2EDatabase.Name(app.Configuration)))
        {
            // D37: fresh throwaway database for browser checks, dropped when the app stops.
            await E2EDatabase.RecreateAndDropOnShutdownAsync(app);
        }
        else
        {
            await using var scope = app.Services.CreateAsyncScope();
            var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
            await using var db = await factory.CreateDbContextAsync();
            if (MigratesAtStartup(app.Environment, app.Configuration))
            {
                await db.Database.MigrateAsync();
            }
            else if (await PendingMigrationsRefusalAsync(db) is { } refusal)
            {
                throw new InvalidOperationException(refusal);
            }
        }

        await SeedAsync(app.Services, app.Environment.IsDevelopment());
        if (DemoSeeder.IsEnabled(app.Configuration) && !app.Environment.IsDevelopment())
        {
            await EnsureDemoSeedFinishedAsync(app.Services);
        }

        if (!MigratesAtStartup(app.Environment, app.Configuration))
        {
            await EnsureAdminExistsAsync(app.Services);
        }

        // D34: the fake gateway only in Development or on the demo database; otherwise startup stops here.
        await PaymentGatewaySetup.EnsureAllowedAsync(app.Services, app.Environment);
    }

    /// <summary>A demo seed that stopped part way is never continued: startup stops and says how to start over (D53).</summary>
    private static async Task EnsureDemoSeedFinishedAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        if (await DemoSeeder.LeftoverDataRefusalAsync(db) is { } refusal)
        {
            throw new InvalidOperationException(refusal);
        }
    }

    /// <summary>A client site nobody can manage must not start: the first start needs the first Admin's login (D38).</summary>
    private static async Task EnsureAdminExistsAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        if ((await users.GetUsersInRoleAsync(AppRoles.Admin)).Count == 0)
        {
            throw new InvalidOperationException(
                $"No Admin user exists. Set {IdentitySeeder.AdminSection}:Email and {IdentitySeeder.AdminSection}:Password " +
                "(with Docker Compose: SEED_ADMIN_EMAIL and SEED_ADMIN_PASSWORD in .env) for the first start, and clear them after the first sign-in (D38).");
        }
    }

    /// <summary>Startup seed on a migrated database; also run by the nightly demo reset.</summary>
    internal static async Task SeedAsync(IServiceProvider services, bool isDevelopment, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();

        // Runtime settings (time zone, language) come from RentalSettings; an unknown time zone stops startup (D52).
        await scope.ServiceProvider.GetRequiredService<CachedRuntimeSettings>().ReloadAsync(cancellationToken);

        await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(isDevelopment);
        await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();

        // D53: off unless Demo:Seed; only fills a database without business data.
        await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync(cancellationToken);
    }
}
