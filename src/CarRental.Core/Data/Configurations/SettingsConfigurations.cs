using CarRental.Core.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Core.Data.Configurations;

public class RentalSettingsConfiguration : IEntityTypeConfiguration<RentalSettings>
{
    public void Configure(EntityTypeBuilder<RentalSettings> builder)
    {
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.TimeZoneId).HasMaxLength(100).IsUnicode(false).IsRequired();
        builder.Property(x => x.CancellationFeeMode).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.ConfirmationMode).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.OnlinePaymentTiming).HasConversion<string>().HasMaxLength(30).IsUnicode(false);
        builder.Property(x => x.OnlinePaymentAmount).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.BrandTheme).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.DefaultLanguage).HasMaxLength(2).IsUnicode(false).IsRequired();
        builder.Property(x => x.CompanyNameAr).HasMaxLength(200);
        builder.Property(x => x.CompanyNameEn).HasMaxLength(200);
        builder.Property(x => x.CompanyPhone).HasMaxLength(30);
        builder.Property(x => x.AdditionalTermsAr).HasMaxLength(RentalSettingsRules.AdditionalTermsMaxLength);
        builder.Property(x => x.AdditionalTermsEn).HasMaxLength(RentalSettingsRules.AdditionalTermsMaxLength);
        builder.Property(x => x.CompanyEmail).HasMaxLength(256);
        builder.Property(x => x.CompanyAddress).HasMaxLength(500);
        builder.Property(x => x.TaxRegistrationNumber).HasMaxLength(50);
        builder.Property(x => x.LogoPath).HasMaxLength(300);
        builder.Property(x => x.HeroImagePath).HasMaxLength(300);

        // The single row with the defaults of Instructions §6 (D22).
        builder.HasData(new RentalSettings
        {
            Id = RentalSettings.SingletonId,
            CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        });
    }
}

public class AppSettingConfiguration : IEntityTypeConfiguration<AppSetting>
{
    public void Configure(EntityTypeBuilder<AppSetting> builder)
    {
        builder.Property(x => x.Key).HasMaxLength(100).IsUnicode(false).IsRequired();
        builder.Property(x => x.Value).HasMaxLength(2000);
        builder.HasIndex(x => x.Key).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}
