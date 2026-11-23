using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Attachments;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Settings;

public class LogoUploadTests : IClassFixture<CoreServicesFixture>
{
    private readonly CoreServicesFixture _core;

    public LogoUploadTests(CoreServicesFixture core)
    {
        _core = core;
        _core.CurrentUser.UserId = 1;
        _core.CurrentUser.SetRoles(AppRoles.Admin);
    }

    [Fact]
    public async Task Logo_is_reencoded_stored_publicly_and_served_by_runtime_settings()
    {
        var result = await Service().UploadLogoAsync(new MemoryStream(UploadRulesTests.Png));

        Assert.True(result.IsSuccess);
        Assert.Contains(ImageSizes.LogoMax, _core.Images.RequestedSizes);
        Assert.True(_core.Storage.Files.ContainsKey((StorageArea.Public, result.Value)));
        Assert.Equal(result.Value, _core.Services.GetRequiredService<IRuntimeSettings>().LogoPath);

        Assert.True((await Service().RemoveLogoAsync()).IsSuccess);
        Assert.Null(_core.Services.GetRequiredService<IRuntimeSettings>().LogoPath);
    }

    [Fact]
    public async Task Logo_rules()
    {
        Assert.Equal(UploadErrors.TypeNotAllowed, (await Service().UploadLogoAsync(new MemoryStream(UploadRulesTests.Pdf))).Errors.Single().Code);

        _core.CurrentUser.SetRoles(AppRoles.Operations);
        Assert.Equal(CommonErrors.Forbidden, (await Service().UploadLogoAsync(new MemoryStream(UploadRulesTests.Png))).Errors.Single().Code);
        _core.CurrentUser.SetRoles(AppRoles.Admin);
    }

    private SettingsService Service() => _core.CreateScope().ServiceProvider.GetRequiredService<SettingsService>();
}
