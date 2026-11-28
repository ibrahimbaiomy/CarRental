using CarRental.Core.Maintenance;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Core.Data.Configurations;

public class MaintenanceConfiguration : IEntityTypeConfiguration<MaintenanceRecord>
{
    public void Configure(EntityTypeBuilder<MaintenanceRecord> builder)
    {
        builder.ToTable("MaintenanceRecords");
        builder.Property(x => x.Type).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.Notes).HasMaxLength(2000);

        // D31: overlap checks per car. Filter syntax is SQL Server specific (D7).
        builder.HasIndex(x => new { x.CarId, x.StartDate, x.EndDate }).HasFilter("[IsDeleted] = 0");

        builder.HasOne(x => x.Car).WithMany().HasForeignKey(x => x.CarId);
    }
}
