using System.Diagnostics;
using CarRental.Core.Data;
using CarRental.Web.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace CarRental.Web.Tests.Infrastructure;

/// <summary>A web app on a database nobody migrated: the client-deployment start without the migration step.</summary>
public sealed class UnmigratedWebFactory : CarRentalWebFactory
{
    protected override bool MigrateBeforeStart => false;

    public string DataFolder => DataRoot;
}

/// <summary>The hosted demo on a database an earlier seed left half filled.</summary>
public sealed class UnfinishedDemoWebFactory : CarRental.Web.Tests.Demo.DemoWebFactory
{
    public string DataFolder => DataRoot;
}

/// <summary>A migrated client site whose first Admin was not set.</summary>
public sealed class NoAdminWebFactory : CarRentalWebFactory
{
    public string DataFolder => DataRoot;

    protected override void AddSettings(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("Seed:Admin:Email", "");
        builder.UseSetting("Seed:Admin:Password", "");
    }
}

/// <summary>
/// D38: outside Development and the demo the app never migrates at startup and refuses to start while migrations are
/// pending; the one-shot step <c>dotnet CarRental.Web.dll --migrate</c> applies them. The demo migrating at startup is
/// covered by <c>DemoSeedTests</c> (its factory does not migrate first).
/// </summary>
public class MigrationStartupTests
{
    [Fact]
    public async Task Without_the_migration_step_the_app_refuses_to_start_with_the_reason()
    {
        var factory = new UnmigratedWebFactory();
        try
        {
            var error = Assert.ThrowsAny<Exception>(() => factory.Server);
            var message = Flatten(error);
            Assert.Contains("migration(s) pending", message, StringComparison.Ordinal);
            Assert.Contains(StartupTasks.MigrateArgument, message, StringComparison.Ordinal);
            Assert.Contains("docker compose run --rm migrate", message, StringComparison.Ordinal);

            // Refusing changed nothing: the database was not even created.
            await using var db = Plain(factory.ConnectionString);
            Assert.False(await db.Database.CanConnectAsync());
        }
        finally
        {
            DisposeQuietly(factory, factory.DataFolder);
        }
    }

    [Fact]
    public async Task The_migrate_command_applies_the_migrations_and_then_the_app_starts()
    {
        var factory = new UnmigratedWebFactory();
        var lifetime = (IAsyncLifetime)factory;
        try
        {
            var first = await RunMigrateAsync(factory.ConnectionString, factory.DataFolder);
            Assert.True(first.ExitCode == 0, first.Output);

            await using (var db = Plain(factory.ConnectionString))
            {
                Assert.Empty(await db.Database.GetPendingMigrationsAsync());
                Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
                Assert.False(await db.Users.AnyAsync()); // the step only migrates; seeding is the app's start
            }

            // Running it again is harmless.
            var second = await RunMigrateAsync(factory.ConnectionString, factory.DataFolder);
            Assert.True(second.ExitCode == 0, second.Output);

            await lifetime.InitializeAsync(); // starts: nothing pending
            using var browser = factory.CreateBrowser();
            Assert.Equal(System.Net.HttpStatusCode.OK, (await browser.GetAsync("cars")).StatusCode);
        }
        finally
        {
            await lifetime.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_first_start_without_the_first_admin_stops_with_the_settings_to_fill()
    {
        var factory = new NoAdminWebFactory();
        try
        {
            var error = await Assert.ThrowsAnyAsync<Exception>(((IAsyncLifetime)factory).InitializeAsync);
            Assert.Contains("Seed:Admin:Email", Flatten(error), StringComparison.Ordinal);
            Assert.Contains("SEED_ADMIN_PASSWORD", Flatten(error), StringComparison.Ordinal);
        }
        finally
        {
            await using var db = Plain(factory.ConnectionString);
            await db.Database.EnsureDeletedAsync();
            DisposeQuietly(factory, factory.DataFolder);
        }
    }

    [Theory]
    [InlineData("Development", null, null, true)]
    [InlineData("Production", "true", null, true)]       // the demo (Demo:Seed)
    [InlineData("Testing", "true", null, true)]
    [InlineData("Production", null, null, false)]        // a client deployment
    [InlineData("Production", "false", null, false)]
    [InlineData("Production", null, "true", false)]      // the old Database:MigrateOnStartup switch has no effect
    [InlineData("Staging", null, null, false)]
    public void Only_Development_and_the_demo_migrate_at_startup(string environment, string? demoSeed, string? oldSwitch, bool migrates)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Demo:Seed"] = demoSeed,
            ["Database:MigrateOnStartup"] = oldSwitch,
        }).Build();

        Assert.Equal(migrates, StartupTasks.MigratesAtStartup(new Environment(environment), configuration));
    }

    [Theory]
    [InlineData(new[] { "--migrate" }, true)]
    [InlineData(new[] { "--MIGRATE", "--urls", "http://x" }, true)]
    [InlineData(new[] { "--urls", "http://x" }, false)]
    public void The_migrate_switch_is_recognized_and_kept_from_the_host(string[] args, bool migrate)
    {
        Assert.Equal(migrate, StartupTasks.IsMigrateCommand(args));
        Assert.DoesNotContain(StartupTasks.HostArguments(args), a => a.Equals(StartupTasks.MigrateArgument, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Runs the built app as a client deployment would: <c>dotnet CarRental.Web.dll --migrate</c> in Production.</summary>
    private static async Task<(int ExitCode, string Output)> RunMigrateAsync(string connectionString, string dataRoot)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "CarRental.Web.dll"));
        start.ArgumentList.Add(StartupTasks.MigrateArgument);
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["ConnectionStrings__DefaultConnection"] = connectionString;
        start.Environment["App__PublicBaseUrl"] = "https://migrate.test/";
        start.Environment["Storage__DataRoot"] = dataRoot;
        start.Environment["Serilog__WriteTo__1__Args__path"] = Path.Combine(dataRoot, "logs", "migrate-.log");
        start.Environment["Smtp__Host"] = "localhost";
        start.Environment["Smtp__FromAddress"] = "noreply@test.local";

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await process.WaitForExitAsync(timeout.Token);
        return (process.ExitCode, await stdout + await stderr);
    }

    [Fact]
    public async Task After_a_demo_seed_that_stopped_part_way_startup_stops_and_says_how_to_start_over()
    {
        var factory = new UnfinishedDemoWebFactory();
        try
        {
            await using (var db = Plain(factory.ConnectionString))
            {
                await db.Database.MigrateAsync();
                db.CarCategories.Add(new CarRental.Core.Fleet.CarCategory { NameAr = "فئة", NameEn = "Economy", Slug = "economy", DepositAmount = 1000m });
                await db.SaveChangesAsync();
            }

            var message = Flatten(await Assert.ThrowsAnyAsync<Exception>(((IAsyncLifetime)factory).InitializeAsync));
            Assert.Contains("an earlier demo seed stopped part way", message, StringComparison.Ordinal);
            Assert.Contains("replace the database with an empty one", message, StringComparison.Ordinal);
        }
        finally
        {
            await using var db = Plain(factory.ConnectionString);
            await db.Database.EnsureDeletedAsync();
            DisposeQuietly(factory, factory.DataFolder);
        }
    }

    private static AppDbContext Plain(string connectionString) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connectionString).Options);

    private static string Flatten(Exception error)
    {
        var parts = new List<string>();
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            parts.Add(e.Message);
        }

        return string.Join(" | ", parts);
    }

    private static void DisposeQuietly(CarRentalWebFactory factory, string dataFolder)
    {
        try
        {
            factory.Dispose();
        }
        catch (Exception)
        {
            // the host never started
        }

        try
        {
            if (Directory.Exists(dataFolder))
            {
                Directory.Delete(dataFolder, recursive: true);
            }
        }
        catch (IOException)
        {
            // Log files may still be open; the temp folder is cleaned by the OS.
        }
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "CarRental.Web";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
