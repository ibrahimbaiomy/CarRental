using System.Linq.Expressions;
using CarRental.Core.Common;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Data;

/// <summary>
/// The single EF Core context. Services never inject it directly: they create a short-lived
/// instance per operation through <c>IDbContextFactory&lt;AppDbContext&gt;</c> (D46).
/// </summary>
public class AppDbContext : DbContext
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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Entity configuration lives in Data/Configurations (IEntityTypeConfiguration<T>).
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        ApplyBaseEntityConventions(modelBuilder);
    }

    private static void ApplyBaseEntityConventions(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var clrType = entityType.ClrType;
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
