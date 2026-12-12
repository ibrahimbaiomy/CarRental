using CarRental.Core.Customers;
using CarRental.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Settings;

/// <summary>
/// Singleton cache of the runtime settings. <see cref="ReloadAsync"/> runs at startup (and fails startup
/// when the stored time zone is unknown, D52) and after every successful save.
/// </summary>
public sealed class CachedRuntimeSettings : IRuntimeSettings
{
    private readonly IServiceScopeFactory _scopeFactory;
    private volatile RuntimeSettingsSnapshot? _current;

    public CachedRuntimeSettings(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public string TimeZoneId => Current.TimeZoneId;

    public bool LanguageSwitcherVisible => Current.LanguageSwitcherVisible;

    public string DefaultLanguage => Current.DefaultLanguage;

    public string? LogoPath => Current.LogoPath;

    public string? HeroImagePath => Current.HeroImagePath;

    public BrandTheme BrandTheme => Current.BrandTheme;

    public int DefaultPageSize => Current.DefaultPageSize;

    public CompanyContact Contact => Current.Contact ?? CompanyContact.None;

    private RuntimeSettingsSnapshot Current =>
        _current ?? throw new InvalidOperationException("Runtime settings are not loaded. Call ReloadAsync at startup.");

    public string? CompanyName(string language)
    {
        var s = Current;
        var preferred = language == Languages.English ? s.CompanyNameEn : s.CompanyNameAr;
        var other = language == Languages.English ? s.CompanyNameAr : s.CompanyNameEn;
        return !string.IsNullOrWhiteSpace(preferred) ? preferred : string.IsNullOrWhiteSpace(other) ? null : other;
    }

    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);

        var settings = await db.RentalSettings.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == RentalSettings.SingletonId, cancellationToken)
            ?? throw new InvalidOperationException("The RentalSettings row is missing. Apply the migrations.");

        if (!RentalSettingsRules.IsKnownTimeZone(settings.TimeZoneId))
        {
            throw new InvalidOperationException(
                $"Stored TimeZoneId '{settings.TimeZoneId}' is not a known time zone on this server (check ICU / tzdata).");
        }

        _current = RuntimeSettingsSnapshot.From(settings);
    }
}
