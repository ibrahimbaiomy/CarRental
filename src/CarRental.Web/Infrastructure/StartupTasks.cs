using CarRental.Core.Data;
using CarRental.Core.Data.Seed;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Web.Infrastructure;

public static class StartupTasks
{
    /// <summary>
    /// Applies migrations when <c>Database:MigrateOnStartup</c> is true (Development default; client
    /// deployments run migrations explicitly, D38), then seeds roles and the first Admin.
    /// </summary>
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();

        if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
        {
            var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
            await using var db = await factory.CreateDbContextAsync();
            await db.Database.MigrateAsync();
        }

        var seeder = scope.ServiceProvider.GetRequiredService<IdentitySeeder>();
        await seeder.SeedAsync(app.Environment.IsDevelopment());

        await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
    }
}
