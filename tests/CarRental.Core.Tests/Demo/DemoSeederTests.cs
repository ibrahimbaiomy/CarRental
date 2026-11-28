using System.Collections.Concurrent;
using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Data.Seed;
using CarRental.Core.Demo;
using CarRental.Core.Maintenance;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CarRental.Core.Tests.Demo;

/// <summary>Seeds the demo once (Demo:Seed, D53) on a throwaway database through the real services.</summary>
public sealed class DemoFixture : IAsyncLifetime
{
    public const string Password = "Demo-Passw0rd";

    public CoreServicesFixture Core { get; } = new();

    public FakeDemoPhotos Photos { get; } = new();

    public bool Seeded { get; private set; }

    public async Task InitializeAsync()
    {
        Core.Settings[DemoSeeder.SeedFlag] = "true";
        Core.Settings[DemoSeeder.PasswordKey] = Password;
        Core.ConfigureServices = services =>
        {
            services.AddSingleton<TimeProvider>(new DemoTimeProvider(Core.Time));
            services.AddSingleton<IActingUser>(Core.CurrentUser);
            services.AddSingleton<IDemoPhotoSource>(Photos);
        };
        await Core.InitializeAsync();

        await using var scope = Core.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(isDevelopment: false);
        await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
        Seeded = await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync();
    }

    public Task DisposeAsync() => Core.DisposeAsync();
}

/// <summary>Two tiny PNG-signed photos per placeholder name; records the order they are opened in.</summary>
public sealed class FakeDemoPhotos : IDemoPhotoSource
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52];

    public ConcurrentQueue<string> Opened { get; } = new();

    public IReadOnlyList<DemoCarFolder> Load(IReadOnlyList<string> placeholderNames) =>
        placeholderNames
            .Select(name => new DemoCarFolder(name, new[] { "b.png", "a.png" }
                .Select(file => new DemoPhoto(file, () =>
                {
                    Opened.Enqueue($"{name}/{file}");
                    return new MemoryStream(Png);
                }))
                .ToList()))
            .ToList();
}

public class DemoSeederTests : IClassFixture<DemoFixture>
{
    private readonly DemoFixture _fixture;
    private readonly CoreServicesFixture _core;

    public DemoSeederTests(DemoFixture fixture)
    {
        _fixture = fixture;
        _core = fixture.Core;
    }

    [Fact]
    public async Task Bookings_exist_in_every_status_and_most_of_the_history_is_in_the_past()
    {
        Assert.True(_fixture.Seeded);
        await using var db = await _core.CreateDbContextAsync();
        var statuses = await db.Bookings.Select(b => b.Status).Distinct().ToListAsync();
        Assert.Equal(Enum.GetValues<BookingStatus>().Order(), statuses.Order());

        // Done through the services at their own time (DemoTimeProvider), then back to the real time.
        var now = _core.Time.GetUtcNow();
        Assert.True(await db.Bookings.MinAsync(b => b.CreatedAt) < now.AddDays(-40));
        Assert.True(await db.Bookings.MaxAsync(b => b.CreatedAt) <= now);
        Assert.Equal(now, _core.Services.GetRequiredService<IClock>().UtcNow);

        Assert.Contains(await db.Bookings.Select(b => b.Source).Distinct().ToListAsync(), s => s == BookingSource.Website);
        Assert.True(await db.Bookings.AnyAsync(b => b.Status == BookingStatus.PickedUp && b.ReturnDate < now)); // overdue
        Assert.True(await db.Bookings.AnyAsync(b => b.Status == BookingStatus.Confirmed && b.ExpiresAt > now)); // open deadline
        Assert.True(await db.Bookings.AnyAsync(b => b.Status == BookingStatus.Completed && b.LateFeeAmount > 0));
        Assert.True(await db.Bookings.AnyAsync(b => b.WithDriver));
    }

    [Fact]
    public async Task Invoices_and_payments_cover_every_kind_and_balance()
    {
        await using var db = await _core.CreateDbContextAsync();
        Assert.Equal(Enum.GetValues<InvoiceType>().Order(), (await db.Invoices.Select(i => i.Type).Distinct().ToListAsync()).Order());
        Assert.Equal(Enum.GetValues<PaymentKind>().Order(), (await db.Payments.Select(p => p.Kind).Distinct().ToListAsync()).Order());

        var causes = await db.Invoices.Where(i => i.Status == InvoiceStatus.Void).Select(i => i.VoidCause!.Value).Distinct().ToListAsync();
        Assert.Equal(Enum.GetValues<InvoiceVoidCause>().Order(), causes.Order());
        Assert.Contains(await db.Invoices.Select(i => i.Status).Distinct().ToListAsync(), s => s == InvoiceStatus.Paid);

        // Completed bookings are settled, except none owe money; the no-show still has its refund due.
        _core.CurrentUser.ActAs(1, [AppRoles.Accountant]);
        var billing = _core.CreateScope().ServiceProvider.GetRequiredService<BillingService>();
        foreach (var id in await db.Bookings.Where(b => b.Status == BookingStatus.Completed).Select(b => b.Id).ToListAsync())
        {
            var money = (await billing.GetBookingBillingAsync(id)).Value.Money;
            Assert.Equal((0m, 0m, 0m), (money.BalanceDue, money.RefundDue, money.DepositHeld));
        }

        var noShow = await db.Bookings.SingleAsync(b => b.Status == BookingStatus.NoShow);
        Assert.True((await billing.GetBookingBillingAsync(noShow.Id)).Value.Money.RefundDue > 0m);
    }

    [Fact]
    public async Task One_account_per_role_and_the_renter_sees_their_bookings()
    {
        await using var scope = _core.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        foreach (var role in AppRoles.All)
        {
            var user = await users.FindByEmailAsync($"demo-{role.ToLowerInvariant()}@example.com");
            Assert.NotNull(user);
            Assert.True(user.EmailConfirmed);
            Assert.True(await users.IsInRoleAsync(user, role));
            Assert.True(await users.CheckPasswordAsync(user, DemoFixture.Password));
        }

        var renter = await users.FindByEmailAsync("demo-customer@example.com");
        _core.CurrentUser.ActAs(renter!.Id, [AppRoles.Customer]);
        var mine = (await scope.ServiceProvider.GetRequiredService<BookingService>().MyBookingsAsync()).Value;
        Assert.True(mine.Count >= 4);
        Assert.NotEmpty((await scope.ServiceProvider.GetRequiredService<BillingService>().MyInvoicesAsync()).Value);
    }

    [Fact]
    public async Task Cars_get_their_photos_in_name_order_and_maintenance_history()
    {
        await using var db = await _core.CreateDbContextAsync();
        Assert.Equal(8, await db.Cars.CountAsync());
        Assert.Equal(3, await db.CarCategories.CountAsync());
        Assert.All(await db.Cars.Select(c => c.Images.Count).ToListAsync(), n => Assert.Equal(2, n));
        Assert.All(await db.Cars.Select(c => c.Images.Count(i => i.IsPrimary)).ToListAsync(), n => Assert.Equal(1, n));

        var corolla = _fixture.Photos.Opened.Where(p => p.StartsWith("Toyota_Corolla/", StringComparison.Ordinal)).ToList();
        Assert.Equal(["Toyota_Corolla/a.png", "Toyota_Corolla/b.png"], corolla);
        Assert.Equal(2024, await db.Cars.Where(c => c.Model == "Corolla").Select(c => c.Year).SingleAsync());

        Assert.True(await db.MaintenanceRecords.AnyAsync(m => m.Type == MaintenanceType.Repair && m.EndDate != null));
        Assert.True(await db.MaintenanceRecords.AnyAsync(m => m.Type == MaintenanceType.Service && m.StartDate > _core.Time.GetUtcNow()));
        Assert.True(await db.Customers.AnyAsync(c => c.IsBlacklisted));
    }

    [Fact]
    public async Task It_runs_once_and_never_on_a_database_with_other_data()
    {
        await using var scope = _core.CreateScope();
        var seeder = scope.ServiceProvider.GetRequiredService<DemoSeeder>();
        Assert.False(await seeder.SeedAsync()); // marked as a demo database

        await using (var db = await _core.CreateDbContextAsync())
        {
            Assert.True(await DemoSeeder.IsDemoDatabaseAsync(db));
            var marker = await db.AppSettings.SingleAsync(s => s.Key == DemoSeeder.MarkerKey);
            marker.Key = "Test.HiddenMarker";
            await db.SaveChangesAsync();
        }

        try
        {
            var bookings = await CountBookingsAsync();
            Assert.False(await seeder.SeedAsync()); // business data present, no marker
            Assert.Equal(bookings, await CountBookingsAsync());
        }
        finally
        {
            await using var db = await _core.CreateDbContextAsync();
            (await db.AppSettings.SingleAsync(s => s.Key == "Test.HiddenMarker")).Key = DemoSeeder.MarkerKey;
            await db.SaveChangesAsync();
        }

        var factory = scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>();
        Assert.False(await new DemoSeeder(factory, Config(seed: false, password: DemoFixture.Password), NullLogger<DemoSeeder>.Instance).SeedAsync());
        Assert.False(await new DemoSeeder(factory, Config(seed: true, password: null), NullLogger<DemoSeeder>.Instance).SeedAsync());
    }

    private async Task<int> CountBookingsAsync()
    {
        await using var db = await _core.CreateDbContextAsync();
        return await db.Bookings.CountAsync();
    }

    private static IConfiguration Config(bool seed, string? password) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [DemoSeeder.SeedFlag] = seed ? "true" : "false",
            [DemoSeeder.PasswordKey] = password,
        }).Build();
}
