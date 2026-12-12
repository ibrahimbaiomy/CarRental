using CarRental.Core.Alerts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Core.Data.Configurations;

/// <summary>D72: filtered indexes keep the count, the list and the clean-up fast however many rows were soft-deleted.</summary>
public class StaffAlertConfiguration : IEntityTypeConfiguration<StaffAlert>
{
    public void Configure(EntityTypeBuilder<StaffAlert> builder)
    {
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(40).IsUnicode(false);
        builder.Property(x => x.Number).HasMaxLength(30).IsUnicode(false);
        builder.Property(x => x.CustomerName).HasMaxLength(200);
        builder.Property(x => x.CarLabel).HasMaxLength(200);
        builder.Property(x => x.Plate).HasMaxLength(20);

        builder.HasOne<Users.ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);

        // The bell (unread count, latest) and the list: one user's rows, newest first.
        builder.HasIndex(x => new { x.UserId, x.ReadAt, x.CreatedAt })
            .HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.UserId, x.CreatedAt })
            .IsDescending(false, true)
            .HasFilter("[IsDeleted] = 0");

        // Clean-up after 90 days.
        builder.HasIndex(x => x.CreatedAt)
            .HasFilter("[IsDeleted] = 0");
    }
}
