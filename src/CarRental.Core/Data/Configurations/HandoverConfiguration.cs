using CarRental.Core.Handovers;
using CarRental.Core.Maintenance;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Core.Data.Configurations;

public class HandoverConfiguration : IEntityTypeConfiguration<Handover>
{
    public void Configure(EntityTypeBuilder<Handover> builder)
    {
        builder.Property(x => x.Type).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.FuelLevel).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.DamageNotes).HasMaxLength(2000);

        // D56: one pickup and one return per booking. Filter syntax is SQL Server specific (D7).
        builder.HasIndex(x => new { x.BookingId, x.Type }).IsUnique().HasFilter("[IsDeleted] = 0");

        builder.HasOne(x => x.Booking).WithMany().HasForeignKey(x => x.BookingId);
        builder.HasOne<MaintenanceRecord>().WithMany().HasForeignKey(x => x.MaintenanceRecordId);
    }
}
