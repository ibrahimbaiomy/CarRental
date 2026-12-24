using System.Text.RegularExpressions;
using CarRental.Core.Data;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Web.Infrastructure.Demo;
using CarRental.Web.Infrastructure.Storage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace CarRental.Web.Tests.Infrastructure;

/// <summary>Shared Windows IIS hosting (D73): the SQL script, the data folders, the keys and the demo reset.</summary>
public sealed class SharedHostingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CarRentalHosting", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task The_committed_script_migrates_an_empty_database_and_can_run_again()
    {
        var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "deploy", "iis", "migrate.sql"));
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(TestDatabase.CreateConnectionString("Script")).Options);
        await db.GetService<Microsoft.EntityFrameworkCore.Storage.IRelationalDatabaseCreator>().CreateAsync();
        try
        {
            await RunAsync(script, db.Database.GetConnectionString()!);

            // Fails when a migration was added without scripts/migration-script.ps1.
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Single(await db.RentalSettings.ToListAsync());

            await RunAsync(script, db.Database.GetConnectionString()!);
            Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task The_demo_reset_needs_a_login_that_can_create_the_database_again()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(TestDatabase.CreateConnectionString("Reset")).Options);
        await db.GetService<Microsoft.EntityFrameworkCore.Storage.IRelationalDatabaseCreator>().CreateAsync();
        try
        {
            await db.Database.OpenConnectionAsync();
            Assert.True(await DemoResetWorker.CanCreateDatabaseAsync(db));

            // A database owner without server rights, as on shared hosting.
            await db.Database.ExecuteSqlRawAsync("CREATE USER shared_owner WITHOUT LOGIN; ALTER ROLE db_owner ADD MEMBER shared_owner;");
            await db.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'shared_owner'");
            Assert.False(await DemoResetWorker.CanCreateDatabaseAsync(db));
            await db.Database.ExecuteSqlRawAsync("REVERT");
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Theory]
    [InlineData("wwwroot/data")]
    [InlineData("wwwroot")]
    public void Data_folders_under_the_web_root_stop_startup(string dataRoot)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Storage(dataRoot));
        Assert.Contains("inside the web root", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_data_folder_that_cannot_be_written_stops_startup_with_the_reason()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "blocked"), "a file where the folder should be");

        var error = Assert.Throws<InvalidOperationException>(() => Storage(Path.Combine(_root, "blocked")));
        Assert.Contains("not writable", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Folders_outside_the_app_are_not_reported_as_at_risk_from_a_redeploy()
    {
        var environment = new WebEnvironment(Path.Combine(_root, "site"));
        Assert.False(Paths(Path.Combine(_root, "site-data"), environment).IsInAppFolder(environment.ContentRootPath));
        Assert.True(Paths("App_Data", environment).IsInAppFolder(environment.ContentRootPath));
        Assert.Null(Paths("App_Data", environment).Refusal(environment.WebRootPath));
    }

    [Fact]
    public void Without_dpapi_the_keys_are_portable_and_a_new_process_reads_what_the_old_one_protected()
    {
        var data = Path.Combine(_root, "data");
        string cookie;
        using (var first = Storage(data, useDpapi: false))
        {
            cookie = first.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Protect("value");
        }

        var key = File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(data, "keys"), "key-*.xml")));
        Assert.DoesNotContain("DpapiXmlDecryptor", key, StringComparison.Ordinal);

        using var second = Storage(data, useDpapi: false);
        Assert.Equal("value", second.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Unprotect(cookie));
    }

    private ServiceProvider Storage(string dataRoot, bool useDpapi = true)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAppStorage(Configuration(dataRoot, useDpapi), new WebEnvironment(Path.Combine(_root, "site")));
        return services.BuildServiceProvider();
    }

    private static StoragePathsOptions Paths(string dataRoot, WebEnvironment environment) =>
        StoragePathsOptions.From(Configuration(dataRoot, useDpapi: true), environment);

    private static IConfiguration Configuration(string dataRoot, bool useDpapi) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:DataRoot"] = dataRoot,
            [StorageSetup.UseDpapiKey] = useDpapi.ToString(),
        }).Build();

    /// <summary>Runs the batches between GO lines on one connection, as SSMS and sqlcmd do.</summary>
    private static async Task RunAsync(string script, string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var batch in Regex.Split(script, @"^GO\s*$", RegexOptions.Multiline).Where(b => !string.IsNullOrWhiteSpace(b)))
        {
            await using var command = new SqlCommand(batch, connection) { CommandTimeout = 120 };
            await command.ExecuteNonQueryAsync();
        }
    }

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "CarRental.slnx")))
        {
            folder = folder.Parent;
        }

        return folder.FullName;
    }

    private sealed class WebEnvironment(string contentRoot) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";

        public string ApplicationName { get; set; } = "CarRental.Web";

        public string ContentRootPath { get; set; } = contentRoot;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();

        public string WebRootPath { get; set; } = Path.Combine(contentRoot, "wwwroot");

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
