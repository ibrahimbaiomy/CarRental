using CarRental.Core.Attachments;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Core.Data.Configurations;

public class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> builder)
    {
        builder.Property(x => x.EntityType).HasMaxLength(50).IsUnicode(false).IsRequired();
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.Path).HasMaxLength(300).IsUnicode(false).IsRequired();
        builder.Property(x => x.OriginalFileName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ContentType).HasMaxLength(100).IsUnicode(false).IsRequired();

        // Lists "documents of this customer" etc.
        builder.HasIndex(x => new { x.EntityType, x.EntityId }).HasFilter("[IsDeleted] = 0");
    }
}
