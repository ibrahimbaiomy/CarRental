using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Settings;

/// <summary>Settings screen (D22): Admin only, checked here as well as in the UI (D14).</summary>
public class SettingsService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly CachedRuntimeSettings _runtimeSettings;

    public SettingsService(
        IDbContextFactory<AppDbContext> contextFactory,
        ICurrentUser currentUser,
        CachedRuntimeSettings runtimeSettings)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _runtimeSettings = runtimeSettings;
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

        var errors = RentalSettingsRules.Validate(dto);
        if (errors.Count > 0)
        {
            return Result<RentalSettingsDto>.Failure(errors);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var s = await db.RentalSettings.SingleAsync(x => x.Id == RentalSettings.SingletonId);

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
        s.ConfirmationMode = d.ConfirmationMode;
        s.OnlinePaymentTiming = d.OnlinePaymentTiming;
        s.OnlinePaymentAmount = d.OnlinePaymentAmount;
        s.AdvancePercent = d.AdvancePercent;
        s.MinRenterAge = d.MinRenterAge;
        s.DefaultLanguage = d.DefaultLanguage;
        s.LanguageSwitcherVisible = d.LanguageSwitcherVisible;
        s.CompanyNameAr = Clean(d.CompanyNameAr);
        s.CompanyNameEn = Clean(d.CompanyNameEn);
        s.CompanyPhone = Clean(d.CompanyPhone);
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
        ConfirmationMode = s.ConfirmationMode,
        OnlinePaymentTiming = s.OnlinePaymentTiming,
        OnlinePaymentAmount = s.OnlinePaymentAmount,
        AdvancePercent = s.AdvancePercent,
        MinRenterAge = s.MinRenterAge,
        DefaultLanguage = s.DefaultLanguage,
        LanguageSwitcherVisible = s.LanguageSwitcherVisible,
        CompanyNameAr = s.CompanyNameAr,
        CompanyNameEn = s.CompanyNameEn,
        CompanyPhone = s.CompanyPhone,
        CompanyEmail = s.CompanyEmail,
        CompanyAddress = s.CompanyAddress,
        TaxRegistrationNumber = s.TaxRegistrationNumber,
        LogoPath = s.LogoPath,
        OpsEmails = opsEmails,
        RowVersion = s.RowVersion,
    };
}
