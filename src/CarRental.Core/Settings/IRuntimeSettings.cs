using CarRental.Core.Customers;

namespace CarRental.Core.Settings;

/// <summary>
/// Settings read on every request (time zone, language, company name). Backed by a cached copy of
/// <see cref="RentalSettings"/>, loaded at startup and refreshed when the settings are saved, so reads
/// are synchronous and cheap. Business operations that must snapshot values (pricing, D11) read
/// <see cref="RentalSettings"/> from their own context instead.
/// Single-instance deployment (D19): the cache is per process.
/// </summary>
public interface IRuntimeSettings
{
    /// <summary>Company time zone (D52). Validated at startup and on save.</summary>
    string TimeZoneId { get; }

    /// <summary>Show the ar/en switcher (D21).</summary>
    bool LanguageSwitcherVisible { get; }

    /// <summary>"ar" or "en"; used without a culture cookie and always when the switcher is hidden (D21).</summary>
    string DefaultLanguage { get; }

    /// <summary>Designed colour theme (D63).</summary>
    BrandTheme BrandTheme { get; }

    /// <summary>Rows per page of the lists until the user picks another size (D69).</summary>
    int DefaultPageSize => CarRental.Core.Common.PageRequest.DefaultPageSize;

    /// <summary>Public storage path of the company logo, or null.</summary>
    string? LogoPath { get; }

    /// <summary>Public storage path of the home hero image (D71), or null.</summary>
    string? HeroImagePath => null;

    /// <summary>Company phone, email and address for the public footer; each null when unset.</summary>
    CompanyContact Contact { get; }

    /// <summary>Company name in the given language, falling back to the other language; null when unset.</summary>
    string? CompanyName(string language);
}

/// <summary>Immutable copy of the values <see cref="IRuntimeSettings"/> serves.</summary>
public sealed record RuntimeSettingsSnapshot(
    string TimeZoneId,
    bool LanguageSwitcherVisible,
    string DefaultLanguage,
    string? CompanyNameAr,
    string? CompanyNameEn,
    string? LogoPath,
    BrandTheme BrandTheme = BrandThemes.Default,
    CompanyContact? Contact = null,
    int DefaultPageSize = CarRental.Core.Common.PageRequest.DefaultPageSize,
    string? HeroImagePath = null)
{
    public static RuntimeSettingsSnapshot From(RentalSettings s) =>
        new(s.TimeZoneId, s.LanguageSwitcherVisible, Languages.OrDefault(s.DefaultLanguage), s.CompanyNameAr, s.CompanyNameEn, s.LogoPath, s.BrandTheme,
            new CompanyContact(s.CompanyPhone, s.CompanyEmail, s.CompanyAddress), s.DefaultPageSize, s.HeroImagePath);
}

/// <summary>Company contact details from the settings (D22).</summary>
public sealed record CompanyContact(string? Phone, string? Email, string? Address)
{
    public static CompanyContact None { get; } = new(null, null, null);

    public bool IsEmpty => Phone is null && Email is null && Address is null;
}
