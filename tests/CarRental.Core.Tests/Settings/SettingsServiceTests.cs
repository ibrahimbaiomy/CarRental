using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Attachments;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Settings;

// One database; tests change the single settings row, so they run one at a time (same class).
public class SettingsServiceTests : IClassFixture<CoreServicesFixture>
{
    private readonly CoreServicesFixture _core;

    public SettingsServiceTests(CoreServicesFixture core)
    {
        _core = core;
        _core.CurrentUser.UserId = 1;
        _core.CurrentUser.SetRoles(AppRoles.Admin);
    }

    [Fact]
    public async Task Migration_creates_the_single_row_with_the_documented_defaults()
    {
        await using var db = await _core.CreateDbContextAsync();
        var s = await db.RentalSettings.SingleAsync();

        Assert.Equal(RentalSettings.SingletonId, s.Id);
        Assert.Equal(60, s.GraceMinutes);
        Assert.Equal(60, s.TurnaroundMinutes);
        Assert.Equal(24, s.MinRentalHours);
        Assert.Equal(120, s.MinLeadTimeMinutes);
        Assert.Equal(30, s.PendingExpiryMinutes);
        Assert.Equal(24, s.ConfirmedPaymentDueHours);
        Assert.Equal("Africa/Cairo", s.TimeZoneId);
        Assert.Equal(CancellationFeeMode.Percent, s.CancellationFeeMode);
        Assert.True(s.CancellationFeeTaxable);
        Assert.Equal(0, s.TaxPercent);
        Assert.Equal(ConfirmationMode.Manual, s.ConfirmationMode);
        Assert.Equal(OnlinePaymentTiming.None, s.OnlinePaymentTiming);
        Assert.Equal(OnlinePaymentAmount.Total, s.OnlinePaymentAmount);
        Assert.Equal(21, s.MinRenterAge);
        Assert.Equal("ar", s.DefaultLanguage);
        Assert.True(s.LanguageSwitcherVisible);
        Assert.Equal(BrandThemes.Default, s.BrandTheme);
        Assert.Equal(10, s.DefaultPageSize);
    }

    [Fact]
    public async Task Save_updates_the_row_ops_emails_and_the_runtime_cache()
    {
        var dto = (await Service().GetAsync()).Value;
        dto.TimeZoneId = "Europe/Berlin";
        dto.DefaultLanguage = "en";
        dto.LanguageSwitcherVisible = false;
        dto.BrandTheme = BrandTheme.EgyptianBlue;
        dto.CompanyPhone = " 0222000000 ";
        dto.CompanyNameAr = " شركة النيل ";
        dto.CompanyNameEn = null;
        dto.TaxPercent = 14;
        dto.OpsEmails = "ops@test.local; boss@test.local";

        var saved = await Service().SaveAsync(dto);

        Assert.True(saved.IsSuccess);
        Assert.Equal(14, saved.Value.TaxPercent);
        Assert.Equal("ops@test.local, boss@test.local", saved.Value.OpsEmails);

        var runtime = _core.Services.GetRequiredService<IRuntimeSettings>();
        Assert.Equal("Europe/Berlin", runtime.TimeZoneId);
        Assert.Equal("en", runtime.DefaultLanguage);
        Assert.False(runtime.LanguageSwitcherVisible);
        Assert.Equal(BrandTheme.EgyptianBlue, runtime.BrandTheme);
        Assert.Equal(new CompanyContact("0222000000", null, null), runtime.Contact);
        Assert.Equal("شركة النيل", runtime.CompanyName("en")); // falls back to the other language
        Assert.Equal("Europe/Berlin", _core.Services.GetRequiredService<IClock>().TimeZone.Id);

        await RestoreDefaultsAsync();
    }

    [Fact]
    public async Task Invalid_combination_is_rejected_and_nothing_changes()
    {
        var dto = (await Service().GetAsync()).Value;
        dto.ConfirmationMode = ConfirmationMode.AutoOnPayment;
        dto.OnlinePaymentTiming = OnlinePaymentTiming.None;

        var result = await Service().SaveAsync(dto);

        Assert.Equal(SettingsErrors.AutoOnPaymentNeedsBeforeConfirmation, result.Errors.Single().Code);
        Assert.Equal(ConfirmationMode.Manual, (await Service().GetAsync()).Value.ConfirmationMode);
    }

    [Fact]
    public async Task Default_page_size_is_one_of_the_offered_sizes()
    {
        var dto = (await Service().GetAsync()).Value;
        dto.DefaultPageSize = 30;
        Assert.Equal(SettingsErrors.InvalidPageSize, (await Service().SaveAsync(dto)).Errors.Single().Code);

        dto.DefaultPageSize = 25;
        Assert.True((await Service().SaveAsync(dto)).IsSuccess);
        Assert.Equal(25, _core.Services.GetRequiredService<IRuntimeSettings>().DefaultPageSize);

        await RestoreDefaultsAsync();
    }

    [Fact]
    public async Task Stale_row_version_is_a_concurrency_conflict()
    {
        var first = (await Service().GetAsync()).Value;
        var second = (await Service().GetAsync()).Value;

        first.GraceMinutes = 30;
        Assert.True((await Service().SaveAsync(first)).IsSuccess);

        second.GraceMinutes = 45;
        var result = await Service().SaveAsync(second);

        Assert.Equal(CommonErrors.ConcurrencyConflict, result.Errors.Single().Code);
        Assert.Equal(30, (await Service().GetAsync()).Value.GraceMinutes);

        await RestoreDefaultsAsync();
    }

    [Fact]
    public async Task Hero_image_upload_is_admin_only_reencoded_and_served_until_removed()
    {
        var runtime = _core.Services.GetRequiredService<IRuntimeSettings>();
        while (_core.Images.RequestedSizes.TryDequeue(out _))
        {
        }

        var path = (await Service().UploadHeroImageAsync(new MemoryStream(UploadRulesTests.Jpeg))).Value;

        Assert.Equal([ImageSizes.HeroImageMax], _core.Images.RequestedSizes);
        Assert.True(_core.Storage.Files.ContainsKey((StorageArea.Public, path)));
        Assert.Equal(path, runtime.HeroImagePath);
        Assert.Equal(path, (await Service().GetAsync()).Value.HeroImagePath);
        Assert.Equal(UploadErrors.TypeNotAllowed,
            (await Service().UploadHeroImageAsync(new MemoryStream(UploadRulesTests.Pdf))).Errors.Single().Code);

        _core.CurrentUser.SetRoles(AppRoles.Operations);
        Assert.Equal(CommonErrors.Forbidden, (await Service().UploadHeroImageAsync(new MemoryStream(UploadRulesTests.Jpeg))).Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden, (await Service().RemoveHeroImageAsync()).Errors.Single().Code);
        _core.CurrentUser.SetRoles(AppRoles.Admin);

        Assert.True((await Service().RemoveHeroImageAsync()).IsSuccess);
        Assert.Null(runtime.HeroImagePath);
    }

    [Fact]
    public async Task Only_admin_can_read_or_save()
    {
        _core.CurrentUser.SetRoles(AppRoles.Operations);

        Assert.Equal(CommonErrors.Forbidden, (await Service().GetAsync()).Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden, (await Service().SaveAsync(new RentalSettingsDto())).Errors.Single().Code);

        _core.CurrentUser.SetRoles(AppRoles.Admin);
    }

    private SettingsService Service() => _core.CreateScope().ServiceProvider.GetRequiredService<SettingsService>();

    private async Task RestoreDefaultsAsync()
    {
        var dto = (await Service().GetAsync()).Value;
        var d = new RentalSettings();
        dto.TimeZoneId = d.TimeZoneId;
        dto.DefaultLanguage = d.DefaultLanguage;
        dto.LanguageSwitcherVisible = d.LanguageSwitcherVisible;
        dto.BrandTheme = d.BrandTheme;
        dto.DefaultPageSize = d.DefaultPageSize;
        dto.GraceMinutes = d.GraceMinutes;
        dto.TaxPercent = d.TaxPercent;
        dto.CompanyNameAr = null;
        dto.OpsEmails = null;
        Assert.True((await Service().SaveAsync(dto)).IsSuccess);
    }
}
