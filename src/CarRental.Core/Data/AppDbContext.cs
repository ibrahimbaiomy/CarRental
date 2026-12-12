using System.Linq.Expressions;
using CarRental.Core.Attachments;
using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Fleet;
using CarRental.Core.Handovers;
using CarRental.Core.Incidents;
using CarRental.Core.Maintenance;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Data;

/// <summary>
/// The single EF Core context, Identity tables included (int keys, D47). Services never inject it
/// directly: they create a short-lived instance per operation through
/// <c>IDbContextFactory&lt;AppDbContext&gt;</c> (D46). Identity stores use the scoped instance
/// registered by <c>AddDbContextFactory</c>.
/// </summary>
public class AppDbContext : IdentityDbContext<ApplicationUser, ApplicationRole, int>
{
    /// <summary>Name of the global soft-delete query filter (D8).</summary>
    public const string SoftDeleteFilter = "SoftDelete";

    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    /// <summary>For derived contexts (tests).</summary>
    protected AppDbContext(DbContextOptions options)
        : base(options)
    {
    }

    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();

    public DbSet<RentalSettings> RentalSettings => Set<RentalSettings>();

    public DbSet<AppSetting> AppSettings => Set<AppSetting>();

    public DbSet<Attachment> Attachments => Set<Attachment>();

    public DbSet<CarCategory> CarCategories => Set<CarCategory>();

    public DbSet<Car> Cars => Set<Car>();

    public DbSet<CarImage> CarImages => Set<CarImage>();

    public DbSet<Booking> Bookings => Set<Booking>();

    public DbSet<MaintenanceRecord> MaintenanceRecords => Set<MaintenanceRecord>();

    public DbSet<Handover> Handovers => Set<Handover>();

    public DbSet<Incident> Incidents => Set<Incident>();

    public DbSet<BookingReminder> BookingReminders => Set<BookingReminder>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<Alerts.StaffAlert> StaffAlerts => Set<Alerts.StaffAlert>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);

        // D52: stored date-times are UTC (offset 0). D10: money is decimal(18,2).
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Entity configuration lives in Data/Configurations (IEntityTypeConfiguration<T>).
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // D29: booking numbers come from a sequence, never MAX+1.
        modelBuilder.HasSequence<long>(BookingNumbers.SequenceName).StartsAt(1).IncrementsBy(1);
        modelBuilder.HasSequence<long>(InvoiceNumbers.SequenceName).StartsAt(1).IncrementsBy(1);
        modelBuilder.HasSequence<long>(IncidentNumbers.SequenceName).StartsAt(1).IncrementsBy(1);

        ApplyBaseEntityConventions(modelBuilder);
    }

    private static void ApplyBaseEntityConventions(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes().ToList())
        {
            var clrType = entityType.ClrType;
            var isOurs = typeof(IHasRowVersion).IsAssignableFrom(clrType) || typeof(ISoftDelete).IsAssignableFrom(clrType);
            if (!isOurs || entityType.IsOwned())
            {
                continue;
            }

            var builder = modelBuilder.Entity(clrType);

            if (typeof(IHasRowVersion).IsAssignableFrom(clrType))
            {
                builder.Property(nameof(IHasRowVersion.RowVersion)).IsRowVersion();
            }

            if (typeof(ISoftDelete).IsAssignableFrom(clrType))
            {
                // Query filters can only be set on the root of a hierarchy.
                if (entityType.BaseType is null)
                {
                    builder.HasQueryFilter(SoftDeleteFilter, BuildNotDeletedFilter(clrType));
                }

                // Never cascade in the database: business rows are only soft deleted (D8).
                foreach (var foreignKey in entityType.GetForeignKeys())
                {
                    foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
                }
            }
        }
    }

    private static LambdaExpression BuildNotDeletedFilter(Type clrType)
    {
        // e => !e.IsDeleted
        var parameter = Expression.Parameter(clrType, "e");
        var isDeleted = Expression.Property(parameter, nameof(ISoftDelete.IsDeleted));
        return Expression.Lambda(Expression.Not(isDeleted), parameter);
    }
}
