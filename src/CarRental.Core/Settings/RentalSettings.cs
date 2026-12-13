using CarRental.Core.Common;

namespace CarRental.Core.Settings;

public enum CancellationFeeMode
{
    Fixed,
    Percent,
}

public enum ConfirmationMode
{
    Manual,
    AutoOnPayment,
}

public enum OnlinePaymentTiming
{
    None,
    BeforeConfirmation,
    AfterConfirmation,
}

public enum OnlinePaymentAmount
{
    Advance,
    Total,
}

/// <summary>
/// Client settings, single row with <see cref="SingletonId"/> (D22). Created by the migration with the
/// defaults of Instructions §6. Business services snapshot what they need at creation time (D11).
/// </summary>
public class RentalSettings : BaseEntity<int>
{
    public const int SingletonId = 1;

    public int GraceMinutes { get; set; } = 60;
    public decimal LateFeePerHour { get; set; }
    public int TurnaroundMinutes { get; set; } = 60;
    public int MinRentalHours { get; set; } = 24;
    public int MinLeadTimeMinutes { get; set; } = 120;
    public int MaxPendingPerCustomer { get; set; } = 2;
    public int PendingExpiryMinutes { get; set; } = 30;
    public int ConfirmedPaymentDueHours { get; set; } = 24;
    public string TimeZoneId { get; set; } = "Africa/Cairo";

    public int FreeCancellationHours { get; set; } = 24;
    public CancellationFeeMode CancellationFeeMode { get; set; } = CancellationFeeMode.Percent;
    public decimal CancellationFeeValue { get; set; }
    public bool CancellationFeeTaxable { get; set; } = true;

    public decimal TaxPercent { get; set; }

    public bool DriverEnabled { get; set; }
    public decimal DriverDailyFee { get; set; }

    /// <summary>D66: delivery to the renter at pickup and collection from them at return, a fixed fee per trip, taxable.</summary>
    public bool DeliveryEnabled { get; set; }
    public decimal DeliveryFee { get; set; }
    public decimal CollectionFee { get; set; }

    public ConfirmationMode ConfirmationMode { get; set; } = ConfirmationMode.Manual;
    public OnlinePaymentTiming OnlinePaymentTiming { get; set; } = OnlinePaymentTiming.None;
    public OnlinePaymentAmount OnlinePaymentAmount { get; set; } = OnlinePaymentAmount.Total;
    public decimal AdvancePercent { get; set; }

    public int MinRenterAge { get; set; } = 21;

    public string DefaultLanguage { get; set; } = "ar";
    public bool LanguageSwitcherVisible { get; set; } = true;

    /// <summary>Rows per page of the lists until the user picks another size (D69); one of <see cref="CarRental.Core.Common.PageRequest.PageSizes"/>.</summary>
    public int DefaultPageSize { get; set; } = CarRental.Core.Common.PageRequest.DefaultPageSize;

    /// <summary>Designed colour theme of the site and staff area (D63).</summary>
    public BrandTheme BrandTheme { get; set; } = BrandThemes.Default;

    public string? CompanyNameAr { get; set; }
    public string? CompanyNameEn { get; set; }
    public string? CompanyPhone { get; set; }
    public string? CompanyEmail { get; set; }

    /// <summary>
    /// Additional terms the settings do not cover (fuel, smoking, mileage, travel outside the governorate), plain text
    /// with line breaks, one per language; shown on the booking page under the terms built from the settings (D67).
    /// </summary>
    public string? AdditionalTermsAr { get; set; }
    public string? AdditionalTermsEn { get; set; }
    public string? CompanyAddress { get; set; }
    public string? TaxRegistrationNumber { get; set; }

    /// <summary>Public file path of the logo (D17); set by the logo upload.</summary>
    public string? LogoPath { get; set; }

    /// <summary>Public file path of the home hero image (D71); set by its upload in Settings → Branding.</summary>
    public string? HeroImagePath { get; set; }
}

/// <summary>Small key/value table for general values (D22).</summary>
public class AppSetting : BaseEntity<int>
{
    public string Key { get; set; } = string.Empty;

    public string? Value { get; set; }
}

public static class AppSettingKeys
{
    /// <summary>Comma-separated emails of operations staff for alerts (D22, D33).</summary>
    public const string OpsEmails = "Notifications.OpsEmails";

    /// <summary>Format of the stored notification templates (D57); the template seeder replaces older ones.</summary>
    public const string TemplateFormat = "Notifications.TemplateFormat";
}
