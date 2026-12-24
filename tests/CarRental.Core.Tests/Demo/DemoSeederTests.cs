using System.Collections.Concurrent;
using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Data.Seed;
using CarRental.Core.Demo;
using CarRental.Core.Maintenance;
using CarRental.Core.Notifications;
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

    public FakeEmailSender Sender { get; } = new();

    /// <summary>The outbox right after seeding, before any test adds rows.</summary>
    public IReadOnlyList<(NotificationStatus Status, bool IsDemoSeed, DateTimeOffset? SentAt, string TemplateKey)> SeedOutbox { get; private set; } = [];

    /// <summary>Emails the dispatcher sent on its first run after the seed.</summary>
    public int DispatchedAfterSeed { get; private set; }

    /// <summary>Reminders the worker's job wrote on its first run after the seed.</summary>
    public int RemindersAfterSeed { get; private set; }

    public async Task InitializeAsync()
    {
        Core.Settings[DemoSeeder.SeedFlag] = "true";
        Core.Settings[DemoSeeder.PasswordKey] = Password;
        Core.ConfigureServices = services =>
        {
            services.AddSingleton<TimeProvider>(new DemoTimeProvider(Core.Time));
            services.AddSingleton<IActingUser>(Core.CurrentUser);
            services.AddSingleton<IDemoPhotoSource>(Photos);
            services.AddSingleton<INotificationSender>(Sender);
        };
        await Core.InitializeAsync();

        await using var scope = Core.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(isDevelopment: false);
        await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
        Seeded = await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync();

        await using (var db = await Core.CreateDbContextAsync())
        {
            SeedOutbox = (await db.Notifications.Select(n => new { n.Status, n.IsDemoSeed, n.SentAt, n.TemplateKey }).ToListAsync())
                .Select(n => (n.Status, n.IsDemoSeed, n.SentAt, n.TemplateKey)).ToList();
        }

        // What the background worker does next (D33, D58): nothing left to send or to remind.
        RemindersAfterSeed = await scope.ServiceProvider.GetRequiredService<BookingReminderService>().SendDueAsync();
        DispatchedAfterSeed = await scope.ServiceProvider.GetRequiredService<NotificationDispatcher>().DispatchPendingAsync(CancellationToken.None);
    }

    public Task DisposeAsync() => Core.DisposeAsync();
}

/// <summary>Two tiny PNG-signed photos per placeholder name; records the order they are opened in.</summary>
public sealed class FakeDemoPhotos : IDemoPhotoSource
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52];

    public ConcurrentQueue<string> Opened { get; } = new();

    /// <summary>How many of the demo cars have a folder.</summary>
    public int Folders { get; init; } = int.MaxValue;

    /// <summary>A folder that is there but holds no photo.</summary>
    public string? Empty { get; init; }

    public IReadOnlyList<DemoCarFolder> Load(IReadOnlyList<string> placeholderNames) =>
        placeholderNames
            .Take(Folders)
            .Select(name => new DemoCarFolder(name, (name == Empty ? [] : new[] { "b.png", "a.png" })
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
    public void Seed_emails_are_stored_as_sent_demo_rows_and_none_goes_out()
    {
        // D53: the nightly reset uses no mail quota.
        Assert.True(_fixture.Seeded);
        Assert.NotEmpty(_fixture.SeedOutbox);
        Assert.All(_fixture.SeedOutbox, n =>
        {
            Assert.Equal(NotificationStatus.Sent, n.Status);
            Assert.True(n.IsDemoSeed);
            Assert.NotNull(n.SentAt);
        });

        // Booking events and the reminders already due (the overdue rental, the open payment deadline) are among them.
        var keys = _fixture.SeedOutbox.Select(n => n.TemplateKey).ToHashSet();
        Assert.Contains(NotificationTemplateKeys.BookingCreated, keys);
        Assert.Contains(NotificationTemplateKeys.BookingOverdue, keys);

        Assert.Equal(0, _fixture.RemindersAfterSeed);
        Assert.Equal(0, _fixture.DispatchedAfterSeed);
        Assert.DoesNotContain(_fixture.Sender.Sent, m => m.Recipient != "visitor@mail.test"); // only the other test's row
    }

    [Fact]
    public async Task After_the_seed_emails_to_seeded_addresses_never_go_out_and_visitors_emails_do()
    {
        // Outside the seed's flow (a later reminder, a staff action on a seeded booking, a visitor's booking), D53.
        Assert.False(DemoSeedScope.IsActive);
        var outbox = _core.Services.GetRequiredService<NotificationOutbox>();
        Notification seeded, mixedCase, visitor;
        await using (var db = await _core.CreateDbContextAsync())
        {
            var values = new Dictionary<string, string> { ["Number"] = "BK-2026-999999" };
            seeded = await outbox.EnqueueEmailAsync(db, NotificationTemplateKeys.BookingOverdue, "en", "demo-operations@example.com", values);
            mixedCase = await outbox.EnqueueEmailAsync(db, NotificationTemplateKeys.BookingConfirmed, "ar", "Demo-Customer@EXAMPLE.COM", values);
            visitor = await outbox.EnqueueEmailAsync(db, NotificationTemplateKeys.BookingConfirmed, "en", "visitor@mail.test", values);
            await db.SaveChangesAsync();
        }

        Assert.All([seeded, mixedCase], n =>
        {
            Assert.Equal(NotificationStatus.Sent, n.Status);
            Assert.True(n.IsDemoSeed);
            Assert.NotNull(n.SentAt);
        });
        Assert.Equal(NotificationStatus.Pending, visitor.Status);
        Assert.False(visitor.IsDemoSeed);

        await using var scope = _core.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotificationDispatcher>().DispatchPendingAsync(CancellationToken.None);
        Assert.Contains(_fixture.Sender.Sent, m => m.Recipient == "visitor@mail.test");
        Assert.DoesNotContain(_fixture.Sender.Sent, m => m.Recipient.EndsWith("example.com", StringComparison.OrdinalIgnoreCase));
        await using var check = await _core.CreateDbContextAsync();
        Assert.Equal(NotificationStatus.Sent, (await check.Notifications.SingleAsync(n => n.Id == visitor.Id)).Status);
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
        var mine = (await scope.ServiceProvider.GetRequiredService<BookingService>().MyBookingsAsync()).Value.Items;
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
