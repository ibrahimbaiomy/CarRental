using CarRental.Core.Fleet;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Core.Data.Configurations;

public class CarCategoryConfiguration : IEntityTypeConfiguration<CarCategory>
{
    public void Configure(EntityTypeBuilder<CarCategory> builder)
    {
        builder.Property(x => x.NameAr).HasMaxLength(100).IsRequired();
        builder.Property(x => x.NameEn).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Slug).HasMaxLength(100).IsUnicode(false).IsRequired();

        // D48: the public filter uses the slug. Unique among non-deleted categories (D8).
        builder.HasIndex(x => x.Slug).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

public class CarConfiguration : IEntityTypeConfiguration<Car>
{
    public void Configure(EntityTypeBuilder<Car> builder)
    {
        builder.Property(x => x.PlateNumber).HasMaxLength(20).IsRequired();
        builder.Property(x => x.NormalizedPlate).HasMaxLength(20).IsRequired();
        builder.Property(x => x.Make).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Model).HasMaxLength(50).IsRequired();
        builder.Property(x => x.SearchText).HasMaxLength(101).IsRequired();
        builder.Property(x => x.Color).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsUnicode(false);

        // D32: one non-deleted car per plate. Filter syntax is SQL Server specific (D7).
        builder.HasIndex(x => x.NormalizedPlate).IsUnique().HasFilter("[IsDeleted] = 0");

        // D48: the public booking link uses the slug. Unique among non-deleted cars (D8).
        builder.Property(x => x.Slug).HasMaxLength(100).IsUnicode(false).IsRequired();
        builder.HasIndex(x => x.Slug).IsUnique().HasFilter("[IsDeleted] = 0");

        builder.HasOne(x => x.Category)
            .WithMany(c => c.Cars)
            .HasForeignKey(x => x.CategoryId);
    }
}

public class CarImageConfiguration : IEntityTypeConfiguration<CarImage>
{
    public void Configure(EntityTypeBuilder<CarImage> builder)
    {
        builder.Property(x => x.Path).HasMaxLength(300).IsUnicode(false).IsRequired();
        builder.Property(x => x.ThumbnailPath).HasMaxLength(300).IsUnicode(false).IsRequired();

        builder.HasOne(x => x.Car)
            .WithMany(c => c.Images)
            .HasForeignKey(x => x.CarId);

        builder.HasIndex(x => new { x.CarId, x.SortOrder }).HasFilter("[IsDeleted] = 0");
    }
}
