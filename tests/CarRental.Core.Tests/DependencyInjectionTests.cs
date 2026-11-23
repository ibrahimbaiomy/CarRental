using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests;

public class DependencyInjectionTests
{
    [Fact]
    public async Task AddCore_provides_a_scoped_context_factory()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = TestDatabase.CreateConnectionString("DI"),
            })
            .Build();
        var services = new ServiceCollection();
        services.AddScoped<ICurrentUser, TestCurrentUser>();
        services.AddSingleton<CarRental.Core.Users.IAccountLinkBuilder, TestAccountLinkBuilder>();
        services.AddSingleton<CarRental.Core.Attachments.IFileStorage, InMemoryFileStorage>();
        services.AddSingleton<CarRental.Core.Fleet.IImageProcessor, FakeImageProcessor>();
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddCore(configuration);

        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        });
        await using var scope = provider.CreateAsyncScope();

        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();

        Assert.NotNull(db);
    }
}
