using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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
        services.AddCore(configuration);
        new IdentityBuilder(typeof(ApplicationUser), typeof(ApplicationRole), services).AddDefaultTokenProviders();

        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        await using var db = await CreateDbContextAsync();
        await db.Database.MigrateAsync();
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
