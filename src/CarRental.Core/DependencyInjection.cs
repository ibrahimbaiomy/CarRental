using CarRental.Core.Data;
using CarRental.Core.Data.Interceptors;
using CarRental.Core.Data.Seed;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.Extensions.Options;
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
    /// The host must register <see cref="Common.ICurrentUser"/>, <see cref="Users.IAccountLinkBuilder"/>,
    /// Identity token providers, and one <see cref="Notifications.INotificationSender"/> per channel.
    /// </summary>
    public static IServiceCollection AddCore(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);
        AddSettingsAndClock(services, configuration);

        AddData(services, configuration);
        services.AddCoreIdentity();

        services.AddScoped<IdentitySeeder>();
        services.AddScoped<UserAccountService>();
        services.AddScoped<CustomerRegistrationService>();
        services.AddScoped<AccountEmailService>();

        services.AddSingleton<NotificationOutbox>();
        services.AddScoped<NotificationDispatcher>();
        services.AddScoped<NotificationTemplateSeeder>();

        return services;
    }

    private static void AddSettingsAndClock(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AppOptions>()
            .Bind(configuration.GetSection(AppOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AppOptions>, AppOptionsValidator>();
        services.AddSingleton<IRuntimeSettings, ConfigurationRuntimeSettings>();
        services.AddSingleton<IClock, Clock>();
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
