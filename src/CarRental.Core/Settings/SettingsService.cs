using CarRental.Core.Attachments;
using CarRental.Core.Billing;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CarRental.Core.Settings;

/// <summary>Settings screen (D22): Admin only, checked here as well as in the UI (D14).</summary>
public class SettingsService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly CachedRuntimeSettings _runtimeSettings;
    private readonly IFileStorage _storage;
    private readonly IImageProcessor _images;
    private readonly UploadOptions _uploadOptions;
    private readonly bool _hasPaymentGateway;

    public SettingsService(
        IDbContextFactory<AppDbContext> contextFactory,
        ICurrentUser currentUser,
        CachedRuntimeSettings runtimeSettings,
        IFileStorage storage,
        IImageProcessor images,
        IOptions<UploadOptions> uploadOptions,
        IEnumerable<IPaymentGateway> paymentGateways)
    {
        _hasPaymentGateway = paymentGateways.Any();
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _runtimeSettings = runtimeSettings;
        _storage = storage;
        _images = images;
        _uploadOptions = uploadOptions.Value;
    }

    /// <summary>A payment gateway is configured (D34); without one the online payment options stay off.</summary>
    public bool HasPaymentGateway => _hasPaymentGateway;

    /// <summary>Replaces the company logo (Admin only): validated, re-encoded to webp at most 600 px, public (D17, D22).</summary>
    /// <param name="content">Seekable stream with the whole upload.</param>
    public Task<Result<string>> UploadLogoAsync(Stream content, CancellationToken cancellationToken = default) =>
        ReplaceImageAsync(content, UploadKind.Logo, ImageSizes.LogoMax, (s, path) => s.LogoPath = path, cancellationToken);

    /// <summary>Removes the logo from the settings (the file stays on disk, D8).</summary>
    public Task<Result> RemoveLogoAsync() => ClearImageAsync(s => s.LogoPath = null);

    /// <summary>
    /// Replaces the home hero image (Admin only, D71): validated like a car photo, re-encoded to webp at most
    /// 2400 px, public. While it is set the home page shows it instead of a featured car.
    /// </summary>
    /// <param name="content">Seekable stream with the whole upload.</param>
    public Task<Result<string>> UploadHeroImageAsync(Stream content, CancellationToken cancellationToken = default) =>
        ReplaceImageAsync(content, UploadKind.CarImage, ImageSizes.HeroImageMax, (s, path) => s.HeroImagePath = path, cancellationToken);

    /// <summary>Removes the hero image from the settings (the file stays on disk, D8).</summary>
    public Task<Result> RemoveHeroImageAsync() => ClearImageAsync(s => s.HeroImagePath = null);

    private async Task<Result<string>> ReplaceImageAsync(
        Stream content, UploadKind kind, int maxDimension, Action<RentalSettings, string> set, CancellationToken cancellationToken)
    {
        if (!_currentUser.IsInRole(AppRoles.Admin))
        {
            return Result<string>.Failure(CommonErrors.Forbidden);
        }

        var header = await UploadRules.ReadHeaderAsync(content, cancellationToken);
        var check = UploadRules.Validate(kind, content.Length, header, _uploadOptions);
        if (check.IsFailure)
        {
            return Result<string>.FromFailure(check);
        }

        var webp = await _images.ToWebpAsync(content, maxDimension, cancellationToken);
        if (webp.IsFailure)
        {
            return Result<string>.FromFailure(webp);
        }

        var path = await _storage.SaveAsync(StorageArea.Public, new MemoryStream(webp.Value.Bytes), ".webp", cancellationToken);

        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var s = await db.RentalSettings.SingleAsync(x => x.Id == RentalSettings.SingletonId, cancellationToken);
        set(s, path);
        await db.SaveChangesAsync(cancellationToken);

        await _runtimeSettings.ReloadAsync(cancellationToken);
        return path;
    }

    private async Task<Result> ClearImageAsync(Action<RentalSettings> clear)
    {
        if (!_currentUser.IsInRole(AppRoles.Admin))
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var s = await db.RentalSettings.SingleAsync(x => x.Id == RentalSettings.SingletonId);
        clear(s);
        await db.SaveChangesAsync();
        await _runtimeSettings.ReloadAsync();
        return Result.Success();
    }

    public async Task<Result<RentalSettingsDto>> GetAsync()
    {
        if (!_currentUser.IsInRole(AppRoles.Admin))
        {
            return Result<RentalSettingsDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var s = await db.RentalSettings.AsNoTracking().SingleAsync(x => x.Id == RentalSettings.SingletonId);
        var opsEmails = await db.AppSettings.AsNoTracking()
            .Where(a => a.Key == AppSettingKeys.OpsEmails)
            .Select(a => a.Value)
            .FirstOrDefaultAsync();

        return ToDto(s, opsEmails);
    }

    public async Task<Result<RentalSettingsDto>> SaveAsync(RentalSettingsDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (!_currentUser.IsInRole(AppRoles.Admin))
        {
            return Result<RentalSettingsDto>.Failure(CommonErrors.Forbidden);
        }

        var errors = RentalSettingsRules.Validate(dto).ToList();

        // D34: online payment needs a configured gateway (Payments:Gateway).
        if (dto.OnlinePaymentTiming != OnlinePaymentTiming.None && !_hasPaymentGateway)
        {
            errors.Add(new Error(SettingsErrors.NoPaymentGateway, nameof(dto.OnlinePaymentTiming)));
        }

        if (errors.Count > 0)
        {
            return Result<RentalSettingsDto>.Failure(errors);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var s = await db.RentalSettings.SingleAsync(x => x.Id == RentalSettings.SingletonId);

        // D22: local times of existing bookings were entered in this zone; it cannot change once bookings exist.
        if (!string.Equals(s.TimeZoneId, dto.TimeZoneId.Trim(), StringComparison.Ordinal)
            && await db.Bookings.IgnoreQueryFilters().AnyAsync())
        {
            return Result<RentalSettingsDto>.Failure(SettingsErrors.TimeZoneLockedByBookings, nameof(dto.TimeZoneId));
        }

        // D46(e): the form's RowVersion is the original value, so a concurrent save is detected.
        db.Entry(s).Property(x => x.RowVersion).OriginalValue = dto.RowVersion;

        Apply(dto, s);
        await SetAppSettingAsync(db, AppSettingKeys.OpsEmails, string.Join(", ", RentalSettingsRules.SplitEmails(dto.OpsEmails)));

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<RentalSettingsDto>.Failure(CommonErrors.ConcurrencyConflict);
        }

        await _runtimeSettings.ReloadAsync();
        return await GetAsync();
    }

    private static async Task SetAppSettingAsync(AppDbContext db, string key, string? value)
    {
        var row = await db.AppSettings.SingleOrDefaultAsync(a => a.Key == key);
        var normalized = string.IsNullOrWhiteSpace(value) ? null : value;
        if (row is null)
        {
            if (normalized is not null)
            {
                db.AppSettings.Add(new AppSetting { Key = key, Value = normalized });
            }
        }
        else
        {
            row.Value = normalized;
        }
    }

    private static void Apply(RentalSettingsDto d, RentalSettings s)
    {
        s.GraceMinutes = d.GraceMinutes;
        s.LateFeePerHour = d.LateFeePerHour;
        s.TurnaroundMinutes = d.TurnaroundMinutes;
        s.MinRentalHours = d.MinRentalHours;
        s.MinLeadTimeMinutes = d.MinLeadTimeMinutes;
        s.MaxPendingPerCustomer = d.MaxPendingPerCustomer;
        s.PendingExpiryMinutes = d.PendingExpiryMinutes;
        s.ConfirmedPaymentDueHours = d.ConfirmedPaymentDueHours;
        s.TimeZoneId = d.TimeZoneId.Trim();
        s.FreeCancellationHours = d.FreeCancellationHours;
        s.CancellationFeeMode = d.CancellationFeeMode;
        s.CancellationFeeValue = d.CancellationFeeValue;
        s.CancellationFeeTaxable = d.CancellationFeeTaxable;
        s.TaxPercent = d.TaxPercent;
        s.DriverEnabled = d.DriverEnabled;
        s.DriverDailyFee = d.DriverDailyFee;
        s.DeliveryEnabled = d.DeliveryEnabled;
        s.DeliveryFee = d.DeliveryFee;
        s.CollectionFee = d.CollectionFee;
        s.ConfirmationMode = d.ConfirmationMode;
        s.OnlinePaymentTiming = d.OnlinePaymentTiming;
        s.OnlinePaymentAmount = d.OnlinePaymentAmount;
        s.AdvancePercent = d.AdvancePercent;
        s.MinRenterAge = d.MinRenterAge;
        s.DefaultLanguage = d.DefaultLanguage;
        s.LanguageSwitcherVisible = d.LanguageSwitcherVisible;
        s.DefaultPageSize = d.DefaultPageSize;
        s.BrandTheme = d.BrandTheme;
        s.CompanyNameAr = Clean(d.CompanyNameAr);
        s.CompanyNameEn = Clean(d.CompanyNameEn);
        s.CompanyPhone = Clean(d.CompanyPhone);
        s.AdditionalTermsAr = Clean(d.AdditionalTermsAr);
        s.AdditionalTermsEn = Clean(d.AdditionalTermsEn);
        s.CompanyEmail = Clean(d.CompanyEmail);
        s.CompanyAddress = Clean(d.CompanyAddress);
        s.TaxRegistrationNumber = Clean(d.TaxRegistrationNumber);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static RentalSettingsDto ToDto(RentalSettings s, string? opsEmails) => new()
    {
        GraceMinutes = s.GraceMinutes,
        LateFeePerHour = s.LateFeePerHour,
        TurnaroundMinutes = s.TurnaroundMinutes,
        MinRentalHours = s.MinRentalHours,
        MinLeadTimeMinutes = s.MinLeadTimeMinutes,
        MaxPendingPerCustomer = s.MaxPendingPerCustomer,
        PendingExpiryMinutes = s.PendingExpiryMinutes,
        ConfirmedPaymentDueHours = s.ConfirmedPaymentDueHours,
        TimeZoneId = s.TimeZoneId,
        FreeCancellationHours = s.FreeCancellationHours,
        CancellationFeeMode = s.CancellationFeeMode,
        CancellationFeeValue = s.CancellationFeeValue,
        CancellationFeeTaxable = s.CancellationFeeTaxable,
        TaxPercent = s.TaxPercent,
        DriverEnabled = s.DriverEnabled,
        DriverDailyFee = s.DriverDailyFee,
        DeliveryEnabled = s.DeliveryEnabled,
        DeliveryFee = s.DeliveryFee,
        CollectionFee = s.CollectionFee,
        ConfirmationMode = s.ConfirmationMode,
        OnlinePaymentTiming = s.OnlinePaymentTiming,
        OnlinePaymentAmount = s.OnlinePaymentAmount,
        AdvancePercent = s.AdvancePercent,
        MinRenterAge = s.MinRenterAge,
        DefaultLanguage = s.DefaultLanguage,
        LanguageSwitcherVisible = s.LanguageSwitcherVisible,
        DefaultPageSize = s.DefaultPageSize,
        BrandTheme = s.BrandTheme,
        CompanyNameAr = s.CompanyNameAr,
        CompanyNameEn = s.CompanyNameEn,
        CompanyPhone = s.CompanyPhone,
        AdditionalTermsAr = s.AdditionalTermsAr,
        AdditionalTermsEn = s.AdditionalTermsEn,
        CompanyEmail = s.CompanyEmail,
        CompanyAddress = s.CompanyAddress,
        TaxRegistrationNumber = s.TaxRegistrationNumber,
        LogoPath = s.LogoPath,
        HeroImagePath = s.HeroImagePath,
        OpsEmails = opsEmails,
        RowVersion = s.RowVersion,
    };
}
