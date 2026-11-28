using CarRental.Core.Data;
using CarRental.Core.Data.Seed;
using CarRental.Core.Demo;
using CarRental.Core.Settings;
using CarRental.Web.Infrastructure.Payments;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Web.Infrastructure;

public static class StartupTasks
{
    /// <summary>
    /// Applies migrations when <c>Database:MigrateOnStartup</c> is true (Development default; client
    /// deployments run migrations explicitly, D38), then seeds roles, the first Admin and, with
    /// <c>Demo:Seed</c>, the demo data (D53), and checks the payment gateway is allowed here (D34).
    /// </summary>
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        if (!string.IsNullOrWhiteSpace(E2EDatabase.Name(app.Configuration)))
        {
            // D54: fresh throwaway database for browser checks, dropped when the app stops.
            await E2EDatabase.RecreateAndDropOnShutdownAsync(app);
        }
        else if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
        {
            await using var scope = app.Services.CreateAsyncScope();
            var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
            await using var db = await factory.CreateDbContextAsync();
            await db.Database.MigrateAsync();
        }

        await SeedAsync(app.Services, app.Environment.IsDevelopment());

        // D34: the fake gateway only in Development or on the demo database; otherwise startup stops here.
        await PaymentGatewaySetup.EnsureAllowedAsync(app.Services, app.Environment);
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
