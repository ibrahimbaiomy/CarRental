using CarRental.Core.Bookings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Core.Data.Configurations;

public class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> builder)
    {
        builder.Property(x => x.Number).HasMaxLength(30).IsUnicode(false).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.ExpiredFromStatus).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.Source).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.CancellationFeeMode).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.CancellationReason).HasMaxLength(500);
        builder.Property(x => x.Notes).HasMaxLength(2000);
        builder.Property(x => x.DeliveryAddress).HasMaxLength(BookingRules.AddressMaxLength);
        builder.Property(x => x.CollectionAddress).HasMaxLength(BookingRules.AddressMaxLength);
        builder.Ignore(x => x.TripFees);

        builder.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");

        // D31: availability / overlap queries. Filter syntax is SQL Server specific (D7).
        builder.HasIndex(x => new { x.CarId, x.Status, x.PickupDate, x.ReturnDate }).HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.CustomerId, x.Status }).HasFilter("[IsDeleted] = 0");
        // Expiry job: pending/confirmed bookings with a deadline.
        builder.HasIndex(x => new { x.Status, x.ExpiresAt }).HasFilter("[IsDeleted] = 0 AND [ExpiresAt] IS NOT NULL");

        builder.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId);
        builder.HasOne(x => x.Car).WithMany().HasForeignKey(x => x.CarId);
    }
}
