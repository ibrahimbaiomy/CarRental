using CarRental.Core.Bookings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Core.Data.Configurations;

public class BookingReminderConfiguration : IEntityTypeConfiguration<BookingReminder>
{
    public void Configure(EntityTypeBuilder<BookingReminder> builder)
    {
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20).IsUnicode(false);

        // D58: each reminder once per booking, kind and target; also stops two workers sending it twice.
        builder.HasIndex(x => new { x.BookingId, x.Kind, x.TargetAt }).IsUnique().HasFilter("[IsDeleted] = 0");

        builder.HasOne<Booking>().WithMany().HasForeignKey(x => x.BookingId);
    }
}
