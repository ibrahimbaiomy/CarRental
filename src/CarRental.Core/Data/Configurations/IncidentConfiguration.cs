using CarRental.Core.Incidents;
using CarRental.Core.Maintenance;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Core.Data.Configurations;

public class IncidentConfiguration : IEntityTypeConfiguration<Incident>
{
    public void Configure(EntityTypeBuilder<Incident> builder)
    {
        builder.ToTable("Incidents");
        builder.Property(x => x.Number).HasMaxLength(30).IsUnicode(false).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(2000).IsRequired();
        builder.Property(x => x.Location).HasMaxLength(200);
        builder.Property(x => x.SearchLocation).HasMaxLength(200).IsRequired();
        builder.Property(x => x.PoliceReportNumber).HasMaxLength(50);
        builder.Property(x => x.Severity).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.EstimatedCost).HasPrecision(18, 2);

        // D29, D8: unique among non-deleted rows. Filter syntax is SQL Server specific (D7).
        builder.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.Status, x.OccurredAt }).HasFilter("[IsDeleted] = 0");

        builder.HasOne(x => x.Car).WithMany().HasForeignKey(x => x.CarId);
        builder.HasOne(x => x.Booking).WithMany().HasForeignKey(x => x.BookingId);
        builder.HasOne<MaintenanceRecord>().WithMany().HasForeignKey(x => x.MaintenanceRecordId);
    }
}
