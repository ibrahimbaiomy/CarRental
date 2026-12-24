using CarRental.Core.Customers;
using CarRental.Core.Data.Seed;
using CarRental.Core.Notifications;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Users;

public sealed class AccountEmailFixture : IAsyncLifetime
{
    public CoreServicesFixture Core { get; } = new();

    public async Task InitializeAsync()
    {
        await Core.InitializeAsync();
        await using var scope = Core.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(isDevelopment: false);
        await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
    }

    public Task DisposeAsync() => Core.DisposeAsync();
}

public class AccountEmailTests : IClassFixture<AccountEmailFixture>
{
    private const string Password = "Passw0rdX";
    private readonly CoreServicesFixture _core;

    public AccountEmailTests(AccountEmailFixture fixture)
    {
        _core = fixture.Core;
    }

    [Fact]
    public async Task Confirmation_link_from_registration_email_confirms_the_account()
    {
        var registered = await RegisterAsync("confirm.flow@test.local");
        var code = TestAccountLinkBuilder.ExtractCode(await LastBodyAsync("confirm.flow@test.local"));

        var result = await Service().ConfirmEmailAsync(registered.UserId, code);

        Assert.True(result.IsSuccess);
        Assert.True((await FindUserAsync("confirm.flow@test.local")).EmailConfirmed);
    }

    [Fact]
    public async Task Outside_the_demo_a_new_account_is_unconfirmed_and_a_second_click_on_the_link_says_so_kindly()
    {
        var registered = await RegisterAsync("second.click@test.local");
        Assert.False((await FindUserAsync("second.click@test.local")).EmailConfirmed);
        var code = TestAccountLinkBuilder.ExtractCode(await LastBodyAsync("second.click@test.local"));

        Assert.Equal(EmailConfirmationOutcome.Confirmed, (await Service().ConfirmEmailAsync(registered.UserId, code)).Value);
        Assert.Equal(EmailConfirmationOutcome.AlreadyConfirmed, (await Service().ConfirmEmailAsync(registered.UserId, code)).Value);
    }

    [Theory]
    [InlineData("not-base64!!")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Malformed_confirmation_code_is_an_invalid_link(string? code)
    {
        var registered = await RegisterAsync($"bad.code.{Guid.NewGuid():N}@test.local");

        var result = await Service().ConfirmEmailAsync(registered.UserId, code);

        Assert.Equal(AccountErrors.InvalidLink, result.Errors.Single().Code);
    }

    [Fact]
    public async Task Resend_queues_a_new_confirmation_only_for_unconfirmed_accounts()
    {
        await RegisterAsync("resend@test.local");

        await Service().ResendEmailConfirmationAsync(new EmailOnlyDto { Email = " RESEND@test.local " }, "en");
        Assert.Equal(2, await CountEmailsAsync("resend@test.local", NotificationTemplateKeys.ConfirmEmail));

        await Service().ResendEmailConfirmationAsync(new EmailOnlyDto { Email = "nobody@test.local" }, "en");
        Assert.Equal(0, await CountEmailsAsync("nobody@test.local", NotificationTemplateKeys.ConfirmEmail));
    }

    [Fact]
    public async Task Password_reset_flow_changes_the_password()
    {
        var registered = await RegisterAsync("reset.flow@test.local");
        await Service().ConfirmEmailAsync(registered.UserId,
            TestAccountLinkBuilder.ExtractCode(await LastBodyAsync("reset.flow@test.local")));

        var send = await Service().SendPasswordResetAsync(new EmailOnlyDto { Email = "reset.flow@test.local" }, "en");
        Assert.True(send.IsSuccess);
        var code = TestAccountLinkBuilder.ExtractCode(await LastBodyAsync("reset.flow@test.local"));

        var reset = await Service().ResetPasswordAsync(new ResetPasswordDto
        {
            Email = "reset.flow@test.local",
            Code = code,
            Password = "NewPassw0rd",
            ConfirmPassword = "NewPassw0rd",
        });

        Assert.True(reset.IsSuccess);
        await using var scope = _core.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync("reset.flow@test.local");
        Assert.True(await users.CheckPasswordAsync(user!, "NewPassw0rd"));

        // The same link cannot be used twice (security stamp changed).
        var reuse = await Service().ResetPasswordAsync(new ResetPasswordDto
        {
            Email = "reset.flow@test.local",
            Code = code,
            Password = "OtherPassw0rd",
            ConfirmPassword = "OtherPassw0rd",
        });
        Assert.Equal(AccountErrors.InvalidLink, reuse.Errors.Single().Code);
    }

    [Fact]
    public async Task Reset_is_not_sent_to_unconfirmed_inactive_or_unknown_accounts_and_never_reveals_it()
    {
        await RegisterAsync("unconfirmed.reset@test.local");

        var unconfirmed = await Service().SendPasswordResetAsync(new EmailOnlyDto { Email = "unconfirmed.reset@test.local" }, "en");
        var unknown = await Service().SendPasswordResetAsync(new EmailOnlyDto { Email = "ghost@test.local" }, "en");

        Assert.True(unconfirmed.IsSuccess);
        Assert.True(unknown.IsSuccess);
        Assert.Equal(0, await CountEmailsAsync("unconfirmed.reset@test.local", NotificationTemplateKeys.ResetPassword));
        Assert.Equal(0, await CountEmailsAsync("ghost@test.local", NotificationTemplateKeys.ResetPassword));
    }

    [Fact]
    public async Task Staff_reset_email_uses_the_page_language()
    {
        await using (var scope = _core.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var staff = new ApplicationUser { UserName = "staff.lang@test.local", Email = "staff.lang@test.local", FullName = "Staff", EmailConfirmed = true };
            Assert.True((await users.CreateAsync(staff, Password)).Succeeded);
        }

        await Service().SendPasswordResetAsync(new EmailOnlyDto { Email = "staff.lang@test.local" }, "en");

        await using var db = await _core.CreateDbContextAsync();
        var row = await db.Notifications.SingleAsync(n => n.Recipient == "staff.lang@test.local");
        Assert.Equal("en", row.Language);
        Assert.Equal("Reset your password", row.Subject);
    }

    private AccountEmailService Service() => _core.CreateScope().ServiceProvider.GetRequiredService<AccountEmailService>();

    private async Task<RegistrationResultDto> RegisterAsync(string email)
    {
        await using var scope = _core.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<CustomerRegistrationService>().RegisterAsync(
            new RegisterCustomerDto { Email = email, FullName = "Renter", Phone = "01000000000", Password = Password, ConfirmPassword = Password },
            "ar");
        Assert.True(result.IsSuccess);
        return result.Value;
    }

    private async Task<string> LastBodyAsync(string recipient)
    {
        await using var db = await _core.CreateDbContextAsync();
        return await db.Notifications.Where(n => n.Recipient == recipient).OrderByDescending(n => n.Id).Select(n => n.Body).FirstAsync();
    }

    private async Task<int> CountEmailsAsync(string recipient, string key)
    {
        await using var db = await _core.CreateDbContextAsync();
        return await db.Notifications.CountAsync(n => n.Recipient == recipient && n.TemplateKey == key);
    }

    private async Task<ApplicationUser> FindUserAsync(string email)
    {
        await using var scope = _core.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email))!;
    }
}
