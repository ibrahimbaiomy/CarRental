using CarRental.Core.Data;
using CarRental.Core.Data.Interceptors;
using CarRental.Core.Data.Seed;
using CarRental.Core.Attachments;
using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Fleet;
using CarRental.Core.Incidents;
using CarRental.Core.Maintenance;
using CarRental.Core.Notifications;
using CarRental.Core.Reports;
using CarRental.Core.Settings;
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
    /// The host must register <see cref="Common.ICurrentUser"/>, <see cref="Users.IAccountLinkBuilder"/>,
    /// Identity token providers, one <see cref="Notifications.INotificationSender"/> per channel,
    /// <see cref="Attachments.IFileStorage"/> and <see cref="Fleet.IImageProcessor"/>.
    /// </summary>
    public static IServiceCollection AddCore(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);
        AddSettingsAndClock(services);

        AddData(services, configuration);
        services.AddCoreIdentity();

        services.AddScoped<IdentitySeeder>();
        services.AddScoped<UserAccountService>();
        services.AddScoped<CustomerRegistrationService>();
        services.AddScoped<CustomerService>();
        services.AddScoped<CustomerSelfService>();
        services.AddScoped<AccountEmailService>();
        services.AddScoped<UserManagementService>();

        services.AddOptions<UploadOptions>();
        services.AddScoped<AttachmentService>();
        services.AddScoped<CarStatusService>();
        services.AddScoped<FleetService>();
        services.AddScoped<CarCatalogService>();
        services.AddScoped<Invoicing>();
        services.AddScoped<BillingService>();
        services.AddScoped<OnlinePaymentService>();
        services.AddScoped<BookingService>();
        services.AddScoped<BookingNotifications>();
        services.AddScoped<BookingReminderService>();
        services.AddScoped<MaintenanceService>();
        services.AddScoped<IncidentService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<Alerts.StaffAlertService>();
        services.AddScoped<ReportService>();

        services.AddSingleton<NotificationOutbox>();
        services.AddScoped<NotificationDispatcher>();
        services.AddScoped<NotificationAdminService>();
        services.AddScoped<NotificationTemplateService>();
        services.AddScoped<NotificationTemplateSeeder>();

        // D53: runs only with Demo:Seed; the host then provides DemoTimeProvider, IActingUser and IDemoPhotoSource.
        services.AddTransient<Demo.DemoSeeder>();
        services.AddScoped<Demo.DemoMode>();

        return services;
    }

    private static void AddSettingsAndClock(IServiceCollection services)
    {
        // Cached RentalSettings; the host calls ReloadAsync at startup (fails on an unknown time zone, D52).
        services.AddSingleton<CachedRuntimeSettings>();
        services.AddSingleton<IRuntimeSettings>(sp => sp.GetRequiredService<CachedRuntimeSettings>());
        services.AddSingleton<IClock, Clock>();
        services.AddScoped<SettingsService>();
    }

    private static void AddData(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);

        services.AddScoped<AuditSoftDeleteInterceptor>();

        // D72: the host replaces the publisher with its in-process one (registered after AddCore); Core alone publishes nothing.
        services.TryAddSingleton<Alerts.IStaffAlertPublisher, Alerts.NoStaffAlertPublisher>();
        services.AddSingleton<StaffAlertPublishInterceptor>();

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
                options.ReplaceService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsSqlGenerator, IdempotentScriptSqlGenerator>();
                options.AddInterceptors(
                    serviceProvider.GetRequiredService<AuditSoftDeleteInterceptor>(),
                    serviceProvider.GetRequiredService<StaffAlertPublishInterceptor>());
            },
            ServiceLifetime.Scoped);
    }
}
