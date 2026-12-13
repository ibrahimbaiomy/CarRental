using CarRental.Core.Common.Validation;

namespace CarRental.Core.Settings;

/// <summary>Settings screen model (D22). Shape checks here; combination rules in <see cref="RentalSettingsRules"/>.</summary>
public class RentalSettingsDto
{
    /// <summary>A copy (the settings screen keeps the last saved values beside the edited ones).</summary>
    public RentalSettingsDto Clone() => (RentalSettingsDto)MemberwiseClone();

    [RangeField(0, 1439)]
    public int GraceMinutes { get; set; }

    [RangeField(0d, 1000000d)]
    public decimal LateFeePerHour { get; set; }

    [RangeField(0, 10_080)]
    public int TurnaroundMinutes { get; set; }

    [RangeField(1, 8_760)]
    public int MinRentalHours { get; set; }

    [RangeField(0, 43_200)]
    public int MinLeadTimeMinutes { get; set; }

    [RangeField(1, 20)]
    public int MaxPendingPerCustomer { get; set; }

    [RangeField(5, 1440)]
    public int PendingExpiryMinutes { get; set; }

    [RangeField(0, 720)]
    public int ConfirmedPaymentDueHours { get; set; }

    [RequiredField]
    [TextLength(100)]
    public string TimeZoneId { get; set; } = string.Empty;

    [RangeField(0, 8_760)]
    public int FreeCancellationHours { get; set; }

    public CancellationFeeMode CancellationFeeMode { get; set; }

    [RangeField(0d, 1000000d)]
    public decimal CancellationFeeValue { get; set; }

    public bool CancellationFeeTaxable { get; set; }

    [RangeField(0d, 100d)]
    public decimal TaxPercent { get; set; }

    public bool DriverEnabled { get; set; }

    [RangeField(0d, 1000000d)]
    public decimal DriverDailyFee { get; set; }

    public bool DeliveryEnabled { get; set; }

    [RangeField(0d, 1000000d)]
    public decimal DeliveryFee { get; set; }

    [RangeField(0d, 1000000d)]
    public decimal CollectionFee { get; set; }

    public ConfirmationMode ConfirmationMode { get; set; }

    public OnlinePaymentTiming OnlinePaymentTiming { get; set; }

    public OnlinePaymentAmount OnlinePaymentAmount { get; set; }

    [RangeField(0d, 100d)]
    public decimal AdvancePercent { get; set; }

    [RangeField(18, 99)]
    public int MinRenterAge { get; set; }

    [RequiredField]
    public string DefaultLanguage { get; set; } = "ar";

    public bool LanguageSwitcherVisible { get; set; }

    /// <summary>One of PageRequest.PageSizes (D69); checked in RentalSettingsRules.</summary>
    public int DefaultPageSize { get; set; } = CarRental.Core.Common.PageRequest.DefaultPageSize;

    public BrandTheme BrandTheme { get; set; } = BrandThemes.Default;

    [TextLength(200)]
    public string? CompanyNameAr { get; set; }

    [TextLength(200)]
    public string? CompanyNameEn { get; set; }

    [TextLength(30)]
    public string? CompanyPhone { get; set; }

    [TextLength(RentalSettingsRules.AdditionalTermsMaxLength)]
    public string? AdditionalTermsAr { get; set; }

    [TextLength(RentalSettingsRules.AdditionalTermsMaxLength)]
    public string? AdditionalTermsEn { get; set; }

    [EmailField]
    [TextLength(256)]
    public string? CompanyEmail { get; set; }

    [TextLength(500)]
    public string? CompanyAddress { get; set; }

    [TextLength(50)]
    public string? TaxRegistrationNumber { get; set; }

    /// <summary>Read-only on this form; changed by the logo upload.</summary>
    public string? LogoPath { get; set; }

    /// <summary>Read-only on this form; changed by the hero image upload (D64).</summary>
    public string? HeroImagePath { get; set; }

    /// <summary>Comma-separated emails (AppSetting <c>Notifications.OpsEmails</c>).</summary>
    [TextLength(2000)]
    public string? OpsEmails { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
