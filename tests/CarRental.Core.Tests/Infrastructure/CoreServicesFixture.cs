using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace CarRental.Core.Tests.Infrastructure;

/// <summary>
/// Real Core wiring (<c>AddCore</c>) over a throwaway SQL Server database created from the migrations.
/// One database per test class (xUnit class fixture).
/// </summary>
public sealed class CoreServicesFixture : IAsyncLifetime
{
    private ServiceProvider? _services;
    private AsyncServiceScope? _fixtureScope;

    public string ConnectionString { get; } = TestDatabase.CreateConnectionString("Core");

    public TestCurrentUser CurrentUser { get; } = new();

    public IServiceProvider Services => _services ?? throw new InvalidOperationException("Fixture not initialized.");

    /// <summary>In-memory file store (the web host uses the local disk).</summary>
    public InMemoryFileStorage Storage { get; } = new();

    /// <summary>Fake image re-encoder (the web host uses SkiaSharp).</summary>
    public FakeImageProcessor Images { get; } = new();

    /// <summary>Online payment gateway (the web host uses the fake gateway or none, D34).</summary>
    public TestPaymentGateway PaymentGateway { get; } = new();

    /// <summary>Controllable clock; starts at the real current time.</summary>
    public FakeTimeProvider Time { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>Extra service registrations (fakes) applied after AddCore.</summary>
    public Action<IServiceCollection>? ConfigureServices { get; set; }

    /// <summary>Extra configuration values for derived fixtures.</summary>
    public Dictionary<string, string?> Settings { get; } = new();

    public AsyncServiceScope CreateScope() => Services.CreateAsyncScope();

    public async Task<AppDbContext> CreateDbContextAsync()
    {
        _fixtureScope ??= Services.CreateAsyncScope();
        var factory = _fixtureScope.Value.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        return await factory.CreateDbContextAsync();
    }

    public async Task InitializeAsync()
    {
        Settings["ConnectionStrings:DefaultConnection"] = ConnectionString;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(Settings).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<ICurrentUser>(CurrentUser);
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<TimeProvider>(Time);
        services.AddSingleton<IAccountLinkBuilder, TestAccountLinkBuilder>();
        services.AddSingleton<CarRental.Core.Attachments.IFileStorage>(Storage);
        services.AddSingleton<CarRental.Core.Fleet.IImageProcessor>(Images);
        services.AddSingleton<CarRental.Core.Billing.IPaymentGateway>(PaymentGateway);
        services.AddCore(configuration);
        new IdentityBuilder(typeof(ApplicationUser), typeof(ApplicationRole), services).AddDefaultTokenProviders();
        ConfigureServices?.Invoke(services);

        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        await using (var db = await CreateDbContextAsync())
        {
            await db.Database.MigrateAsync();
        }

        // Same as web startup: runtime settings come from the RentalSettings row.
        await Services.GetRequiredService<CachedRuntimeSettings>().ReloadAsync();
    }

    public async Task DisposeAsync()
    {
        if (_services is null)
        {
            return;
        }

        await using (var db = await CreateDbContextAsync())
        {
            await db.Database.EnsureDeletedAsync();
        }

        if (_fixtureScope is not null)
        {
            await _fixtureScope.Value.DisposeAsync();
        }

        await _services.DisposeAsync();
    }
}
