using System.Collections.Concurrent;
using CarRental.Core.Common;
using CarRental.Core.Data.Seed;
using CarRental.Core.Demo;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CarRental.Core.Tests.Demo;

/// <summary>D53: the demo seeds with any number of car folders; each run fills its own database.</summary>
public class DemoCarFolderTests
{
    private const int AllBookings = 19;

    /// <summary>Bookings left when only the first n cars exist: a scenario needs every car it uses.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 2)]
    [InlineData(2, 5)]
    [InlineData(3, 7)]
    [InlineData(4, 9)]
    [InlineData(5, 12)]
    [InlineData(6, 14)]
    [InlineData(7, 16)] // slot 6 exists, but "change car" also needs slot 7
    [InlineData(8, AllBookings)]
    public async Task Seeds_with_any_number_of_car_folders(int folders, int bookings)
    {
        await using var run = await SeedRun.StartAsync(new FakeDemoPhotos { Folders = folders });
        Assert.True(await run.SeedAsync());

        await using var db = await run.Core.CreateDbContextAsync();
        Assert.True(await DemoSeeder.IsDemoDatabaseAsync(db));
        Assert.Equal(folders, await db.Cars.CountAsync());
        Assert.Equal(bookings, await db.Bookings.CountAsync());
        Assert.Equal(folders == 8, run.Log.Warnings.IsEmpty);
        if (folders < 8)
        {
            Assert.Contains(run.Log.Warnings, w => w.Contains("missing", StringComparison.Ordinal) && w.Contains("Mercedes_C200_AMG_2023", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task An_empty_folder_is_named_in_the_log_and_not_reported_as_missing()
    {
        await using var run = await SeedRun.StartAsync(new FakeDemoPhotos { Empty = "BMW_320i_2024" });
        Assert.True(await run.SeedAsync());

        await using var db = await run.Core.CreateDbContextAsync();
        Assert.Equal(7, await db.Cars.CountAsync());
        var warning = Assert.Single(run.Log.Warnings);
        Assert.Contains("without photos: BMW_320i_2024", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_seed_that_fails_part_way_is_reported_at_the_next_start_and_an_empty_database_seeds_again()
    {
        var photos = new FailingPhotos();
        await using var run = await SeedRun.StartAsync(photos);
        await Assert.ThrowsAsync<IOException>(run.SeedAsync);

        // Next start: nothing is added to the partial data, and the reason says what to do.
        photos.Fail = false;
        await using (var db = await run.Core.CreateDbContextAsync())
        {
            var categories = await db.CarCategories.CountAsync();
            Assert.False(await run.SeedAsync());
            Assert.Equal(categories, await db.CarCategories.CountAsync());
            Assert.False(await DemoSeeder.IsDemoDatabaseAsync(db));
            Assert.Contains("stopped part way", await DemoSeeder.LeftoverDataRefusalAsync(db), StringComparison.Ordinal);
            Assert.Contains(run.Log.Warnings, w => w.Contains("replace the database with an empty one", StringComparison.Ordinal));

            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();
            Assert.Null(await DemoSeeder.LeftoverDataRefusalAsync(db));
        }

        Assert.True(await run.SeedAsync());
    }

    [Fact]
    public async Task An_unreadable_photo_folder_fails_before_anything_is_written()
    {
        var photos = new FailingPhotos { FailOnLoad = true };
        await using var run = await SeedRun.StartAsync(photos);
        await Assert.ThrowsAsync<IOException>(run.SeedAsync);

        await using var db = await run.Core.CreateDbContextAsync();
        Assert.Null(await DemoSeeder.LeftoverDataRefusalAsync(db)); // still empty: the next start can seed
    }

    private sealed class SeedRun : IAsyncDisposable
    {
        public CoreServicesFixture Core { get; } = new();

        public WarningLog Log { get; } = new();

        public static async Task<SeedRun> StartAsync(IDemoPhotoSource photos)
        {
            var run = new SeedRun();
            run.Core.Settings[DemoSeeder.SeedFlag] = "true";
            run.Core.Settings[DemoSeeder.PasswordKey] = DemoFixture.Password;
            run.Core.ConfigureServices = services =>
            {
                services.AddSingleton<TimeProvider>(new DemoTimeProvider(run.Core.Time));
                services.AddSingleton<IActingUser>(run.Core.CurrentUser);
                services.AddSingleton(photos);
                services.AddSingleton<ILogger<DemoSeeder>>(run.Log);
            };
            await run.Core.InitializeAsync();
            return run;
        }

        /// <summary>One start: the same seeders in the same order as the web app.</summary>
        public async Task<bool> SeedAsync()
        {
            await using var scope = Core.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(isDevelopment: false);
            await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
            return await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync();
        }

        public async ValueTask DisposeAsync() => await Core.DisposeAsync();
    }

    /// <summary>All folders, but the disk fails: on the listing, or on the first photo.</summary>
    private sealed class FailingPhotos : IDemoPhotoSource
    {
        public bool Fail { get; set; } = true;

        public bool FailOnLoad { get; init; }

        public IReadOnlyList<DemoCarFolder> Load(IReadOnlyList<string> placeholderNames)
        {
            if (FailOnLoad)
            {
                throw new IOException("listing failed");
            }

            return Fail
                ? placeholderNames.Select(n => new DemoCarFolder(n, [new DemoPhoto("a.png", () => throw new IOException("photo failed"))])).ToList()
                : new FakeDemoPhotos().Load(placeholderNames);
        }
    }

    private sealed class WarningLog : ILogger<DemoSeeder>
    {
        public ConcurrentQueue<string> Warnings { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                Warnings.Enqueue(formatter(state, exception));
            }
        }
    }
}
