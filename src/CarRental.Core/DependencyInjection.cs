using CarRental.Core.Data;
using CarRental.Core.Data.Interceptors;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CarRental.Core;

public static class DependencyInjection
{
    public const string ConnectionStringName = "DefaultConnection";

    /// <summary>
    /// Registers all Core services (data access, feature services). Called once from CarRental.Web.
    /// The host must register an <see cref="Common.ICurrentUser"/> implementation.
    /// </summary>
    public static IServiceCollection AddCore(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);

        AddData(services, configuration);
        services.AddCoreIdentity();

        return services;
    }

    private static void AddData(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);

        services.AddScoped<AuditSoftDeleteInterceptor>();

        // Scoped factory so the interceptor can use the scoped ICurrentUser (D46).
        services.AddDbContextFactory<AppDbContext>(
            (serviceProvider, options) =>
            {
                if (string.IsNullOrWhiteSpace(connectionString))
                {
                    throw new InvalidOperationException(
                        $"Connection string '{ConnectionStringName}' is missing. Set it with dotnet user-secrets or an environment variable.");
                }

                options.UseSqlServer(connectionString);
                options.AddInterceptors(serviceProvider.GetRequiredService<AuditSoftDeleteInterceptor>());
            },
            ServiceLifetime.Scoped);
    }
}
