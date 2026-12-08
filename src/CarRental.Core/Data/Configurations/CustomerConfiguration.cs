using CarRental.Core.Customers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Core.Data.Configurations;

public class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.Property(x => x.FullName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.SearchName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Phone).HasMaxLength(30).IsRequired();
        builder.Property(x => x.Email).HasMaxLength(256);
        builder.Property(x => x.NormalizedEmail).HasMaxLength(256);
        builder.Property(x => x.NationalId).HasMaxLength(50);
        builder.Property(x => x.LicenseNumber).HasMaxLength(50);
        builder.Property(x => x.PreferredLanguage).HasMaxLength(2).IsUnicode(false).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(2000);
        builder.Property(x => x.BlacklistReason).HasMaxLength(500);

        // D49: national ID and license number are stored normalized and unique among non-deleted customers.
        builder.HasIndex(x => x.NationalId)
            .IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [NationalId] IS NOT NULL");
        builder.HasIndex(x => x.LicenseNumber)
            .IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [LicenseNumber] IS NOT NULL");

        // D49: one non-deleted customer per email. Filter syntax is SQL Server specific (D7).
        builder.HasIndex(x => x.NormalizedEmail)
            .IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [NormalizedEmail] IS NOT NULL");

        // One customer per login account.
        builder.HasIndex(x => x.ApplicationUserId)
            .IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [ApplicationUserId] IS NOT NULL");

        builder.HasIndex(x => x.Phone);

        builder.HasOne(x => x.ApplicationUser)
            .WithMany()
            .HasForeignKey(x => x.ApplicationUserId);
    }
}
