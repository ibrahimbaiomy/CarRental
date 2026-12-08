using CarRental.Core.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Core.Data.Configurations;

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.Property(x => x.Channel).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.Recipient).HasMaxLength(256).IsRequired();
        builder.Property(x => x.Subject).HasMaxLength(300).IsRequired();
        builder.Property(x => x.SearchSubject).HasMaxLength(300).IsRequired();
        builder.Property(x => x.Body).IsRequired();
        builder.Property(x => x.TemplateKey).HasMaxLength(100).IsUnicode(false).IsRequired();
        builder.Property(x => x.Language).HasMaxLength(2).IsUnicode(false).IsRequired();
        builder.Property(x => x.Error).HasMaxLength(2000);
        builder.Property(x => x.RelatedEntityType).HasMaxLength(50).IsUnicode(false);

        // Dispatcher query: pending rows due now.
        builder.HasIndex(x => new { x.Status, x.NextAttemptAt })
            .HasFilter("[IsDeleted] = 0");
    }
}

public class NotificationTemplateConfiguration : IEntityTypeConfiguration<NotificationTemplate>
{
    public void Configure(EntityTypeBuilder<NotificationTemplate> builder)
    {
        builder.Property(x => x.Key).HasMaxLength(100).IsUnicode(false).IsRequired();
        builder.Property(x => x.Language).HasMaxLength(2).IsUnicode(false).IsRequired();
        builder.Property(x => x.Subject).HasMaxLength(300).IsRequired();
        builder.Property(x => x.Body).IsRequired();

        builder.HasIndex(x => new { x.Key, x.Language })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
    }
}
