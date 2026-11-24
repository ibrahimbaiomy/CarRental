using CarRental.Core;
using CarRental.Core.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Web.Infrastructure;

/// <summary>
/// Browser checks run against a throwaway database, never the dev database (D54). When
/// <c>E2E:Database</c> is set (by scripts/e2e.ps1), the connection string keeps its server and
/// credentials but points to that database; it is recreated at startup and dropped at shutdown.
/// </summary>
public static class E2EDatabase
{
    public const string ConfigKey = "E2E:Database";
    public const string RequiredSuffix = "_E2E";

    public static string? Name(IConfiguration configuration) => configuration[ConfigKey];

    /// <summary>Points the app at the E2E database. Development only, and the name must end with "_E2E".</summary>
    public static void Apply(WebApplicationBuilder builder)
    {
        var name = Name(builder.Configuration);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        if (!builder.Environment.IsDevelopment())
        {
            throw new InvalidOperationException($"{ConfigKey} is only allowed in the Development environment.");
        }

        if (!name.EndsWith(RequiredSuffix, StringComparison.Ordinal) || name.Length <= RequiredSuffix.Length)
        {
            throw new InvalidOperationException($"{ConfigKey} must end with '{RequiredSuffix}' (got '{name}'); refusing to touch another database.");
        }

        var key = $"ConnectionStrings:{DependencyInjection.ConnectionStringName}";
        var connection = new SqlConnectionStringBuilder(builder.Configuration[key]) { InitialCatalog = name };
        builder.Configuration[key] = connection.ConnectionString;
    }

    /// <summary>Drops any leftover E2E database, creates it from the migrations, and drops it when the app stops.</summary>
    public static async Task RecreateAndDropOnShutdownAsync(WebApplication app)
    {
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
            await using var db = await factory.CreateDbContextAsync();
            EnsureE2E(db);
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();
        }

        var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
        lifetime.ApplicationStopped.Register(() =>
        {
            using var scope = app.Services.CreateScope();
            var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
            using var db = factory.CreateDbContext();
            EnsureE2E(db);
            db.Database.EnsureDeleted();
            app.Logger.LogInformation("E2E database {Database} dropped", db.Database.GetDbConnection().Database);
        });
    }

    /// <summary>Last guard before dropping: the connected database must be an E2E one.</summary>
    private static void EnsureE2E(AppDbContext db)
    {
        var database = new SqlConnectionStringBuilder(db.Database.GetConnectionString()).InitialCatalog;
        if (!database.EndsWith(RequiredSuffix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Refusing to drop '{database}': not an E2E database.");
        }
    }
}
