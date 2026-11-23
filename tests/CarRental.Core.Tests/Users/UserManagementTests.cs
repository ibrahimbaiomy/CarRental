using CarRental.Core.Common;
using CarRental.Core.Data.Seed;
using CarRental.Core.Notifications;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Users;

public sealed class UserManagementFixture : IAsyncLifetime
{
    public CoreServicesFixture Core { get; } = new();

    public int AdminId { get; private set; }

    public async Task InitializeAsync()
    {
        Core.Settings["Seed:Admin:Email"] = "first.admin@test.local";
        Core.Settings["Seed:Admin:Password"] = "Adm1nPassw0rd";
        await Core.InitializeAsync();
        await using var scope = Core.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(isDevelopment: false);
        await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
        AdminId = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync("first.admin@test.local"))!.Id;
    }

    public Task DisposeAsync() => Core.DisposeAsync();
}

public class UserManagementTests : IClassFixture<UserManagementFixture>
{
    private readonly CoreServicesFixture _core;
    private readonly int _adminId;

    public UserManagementTests(UserManagementFixture fixture)
    {
        _core = fixture.Core;
        _adminId = fixture.AdminId;
        _core.CurrentUser.UserId = _adminId;
        _core.CurrentUser.SetRoles(AppRoles.Admin);
    }

    [Fact]
    public async Task Created_staff_has_role_confirmed_email_no_password_and_an_invitation_in_the_admin_language()
    {
        var id = (await Service().CreateStaffAsync(new StaffCreateDto { FullName = " Mona ", Email = "mona@test.local", Role = AppRoles.Reception }, "en")).Value;

        await using (var scope = _core.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByIdAsync(id.ToString()))!;
            Assert.Equal("Mona", user.FullName);
            Assert.True(user.EmailConfirmed);
            Assert.Null(user.PasswordHash);
            Assert.Equal([AppRoles.Reception], await users.GetRolesAsync(user));
        }

        await using var db = await _core.CreateDbContextAsync();
        var invite = await db.Notifications.SingleAsync(n => n.Recipient == "mona@test.local");
        Assert.Equal(NotificationTemplateKeys.StaffInvite, invite.TemplateKey);
        Assert.Equal("en", invite.Language);
        Assert.Contains("Account/ResetPassword?code=", invite.Body);

        var listed = (await Service().ListStaffAsync(new StaffFilterDto { Search = "mona" })).Value.Items.Single();
        Assert.False(listed.HasPassword);
        Assert.Equal(AppRoles.Reception, listed.Role);
    }

    [Fact]
    public async Task Invitation_link_sets_the_password_and_the_user_can_sign_in()
    {
        await Service().CreateStaffAsync(new StaffCreateDto { FullName = "Omar", Email = "omar@test.local", Role = AppRoles.Operations }, "ar");
        string body;
        await using (var db = await _core.CreateDbContextAsync())
        {
            body = await db.Notifications.Where(n => n.Recipient == "omar@test.local").Select(n => n.Body).SingleAsync();
        }

        var reset = await _core.CreateScope().ServiceProvider.GetRequiredService<AccountEmailService>().ResetPasswordAsync(new ResetPasswordDto
        {
            Email = "omar@test.local",
            Code = TestAccountLinkBuilder.ExtractCode(body),
            Password = "0marPassw0rd",
            ConfirmPassword = "0marPassw0rd",
        });

        Assert.True(reset.IsSuccess);
        await using var scope = _core.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync("omar@test.local"))!;
        Assert.True(await users.CheckPasswordAsync(user, "0marPassw0rd"));
        Assert.True(await scope.ServiceProvider.GetRequiredService<IUserConfirmation<ApplicationUser>>().IsConfirmedAsync(users, user));
    }

    [Fact]
    public async Task Customer_role_duplicate_email_and_non_admin_are_rejected()
    {
        Assert.Equal(StaffErrors.InvalidRole,
            (await Service().CreateStaffAsync(new StaffCreateDto { FullName = "X", Email = "x@test.local", Role = AppRoles.Customer }, "ar")).Errors.Single().Code);

        await Service().CreateStaffAsync(new StaffCreateDto { FullName = "Dup", Email = "dup.staff@test.local", Role = AppRoles.Reception }, "ar");
        var duplicate = await Service().CreateStaffAsync(new StaffCreateDto { FullName = "Dup 2", Email = "DUP.staff@test.local", Role = AppRoles.Reception }, "ar");
        Assert.Contains(duplicate.Errors, e => e.Code is "Identity.DuplicateEmail" or "Identity.DuplicateUserName");

        _core.CurrentUser.SetRoles(AppRoles.Operations);
        Assert.Equal(CommonErrors.Forbidden, (await Service().ListStaffAsync(new StaffFilterDto())).Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden,
            (await Service().CreateStaffAsync(new StaffCreateDto { FullName = "Y", Email = "y@test.local", Role = AppRoles.Reception }, "ar")).Errors.Single().Code);
        _core.CurrentUser.SetRoles(AppRoles.Admin);
    }

    [Fact]
    public async Task Role_change_replaces_the_role_and_updates_the_security_stamp()
    {
        var id = (await Service().CreateStaffAsync(new StaffCreateDto { FullName = "Role", Email = "role@test.local", Role = AppRoles.Reception }, "ar")).Value;
        var stampBefore = await StampAsync(id);

        var edit = (await Service().GetStaffAsync(id)).Value;
        edit.Role = AppRoles.Accountant;
        edit.FullName = "Role Changed";
        Assert.True((await Service().UpdateStaffAsync(edit)).IsSuccess);

        var after = (await Service().GetStaffAsync(id)).Value;
        Assert.Equal(AppRoles.Accountant, after.Role);
        Assert.Equal("Role Changed", after.FullName);
        Assert.NotEqual(stampBefore, await StampAsync(id));
    }

    [Fact]
    public async Task Admin_cannot_remove_own_admin_role_or_deactivate_the_last_active_admin()
    {
        var self = (await Service().GetStaffAsync(_adminId)).Value;
        self.Role = AppRoles.Operations;
        Assert.Equal(StaffErrors.CannotChangeOwnAdminRole, (await Service().UpdateStaffAsync(self)).Errors.Single().Code);

        // Another admin acting while the first admin is the only other active one.
        var secondId = (await Service().CreateStaffAsync(new StaffCreateDto { FullName = "Second", Email = "second.admin@test.local", Role = AppRoles.Admin }, "ar")).Value;
        var accounts = _core.CreateScope().ServiceProvider.GetRequiredService<UserAccountService>();
        Assert.True((await accounts.SetActiveAsync(secondId, false)).IsSuccess); // first admin stays active

        _core.CurrentUser.UserId = secondId; // acting as the (now inactive) second admin, an edge case
        Assert.Equal(StaffErrors.LastActiveAdmin,
            (await _core.CreateScope().ServiceProvider.GetRequiredService<UserAccountService>().SetActiveAsync(_adminId, false)).Errors.Single().Code);
        var first = (await Service().GetStaffAsync(_adminId)).Value;
        first.Role = AppRoles.Reception;
        Assert.Equal(StaffErrors.LastActiveAdmin, (await Service().UpdateStaffAsync(first)).Errors.Single().Code);

        _core.CurrentUser.UserId = _adminId;
    }

    [Fact]
    public async Task Stale_edit_is_a_concurrency_conflict()
    {
        var id = (await Service().CreateStaffAsync(new StaffCreateDto { FullName = "Conc", Email = "conc@test.local", Role = AppRoles.Reception }, "ar")).Value;
        var a = (await Service().GetStaffAsync(id)).Value;
        var b = (await Service().GetStaffAsync(id)).Value;

        a.FullName = "First";
        Assert.True((await Service().UpdateStaffAsync(a)).IsSuccess);
        b.FullName = "Second";

        Assert.Equal(CommonErrors.ConcurrencyConflict, (await Service().UpdateStaffAsync(b)).Errors.Single().Code);
    }

    [Fact]
    public async Task Form_opened_before_the_password_was_set_is_stale()
    {
        var id = (await Service().CreateStaffAsync(new StaffCreateDto { FullName = "Stale", Email = "stale@test.local", Role = AppRoles.Reception }, "ar")).Value;
        var form = (await Service().GetStaffAsync(id)).Value;

        await using (var scope = _core.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByIdAsync(id.ToString()))!;
            var token = await users.GeneratePasswordResetTokenAsync(user);
            Assert.True((await users.ResetPasswordAsync(user, token, "StalePassw0rd")).Succeeded);
        }

        form.Role = AppRoles.Operations;
        Assert.Equal(CommonErrors.ConcurrencyConflict, (await Service().UpdateStaffAsync(form)).Errors.Single().Code);
    }

    [Fact]
    public async Task Password_email_is_an_invitation_until_a_password_exists_then_a_reset()
    {
        var id = (await Service().CreateStaffAsync(new StaffCreateDto { FullName = "Mail", Email = "mail.staff@test.local", Role = AppRoles.Reception }, "ar")).Value;

        Assert.True((await Service().SendPasswordEmailAsync(id, "en")).IsSuccess);
        await using (var scope = _core.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            await users.AddPasswordAsync((await users.FindByIdAsync(id.ToString()))!, "MailPassw0rd");
        }

        Assert.True((await Service().SendPasswordEmailAsync(id, "en")).IsSuccess);

        await using var db = await _core.CreateDbContextAsync();
        var keys = await db.Notifications.Where(n => n.Recipient == "mail.staff@test.local").OrderBy(n => n.Id).Select(n => n.TemplateKey).ToListAsync();
        Assert.Equal([NotificationTemplateKeys.StaffInvite, NotificationTemplateKeys.StaffInvite, NotificationTemplateKeys.ResetPassword], keys);
    }

    [Fact]
    public async Task Unlock_clears_the_lockout()
    {
        var id = (await Service().CreateStaffAsync(new StaffCreateDto { FullName = "Lock", Email = "lock@test.local", Role = AppRoles.Reception }, "ar")).Value;
        await using (var scope = _core.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            await users.SetLockoutEndDateAsync((await users.FindByIdAsync(id.ToString()))!, _core.Time.GetUtcNow().AddMinutes(15));
        }

        Assert.True((await Service().GetStaffAsync(id)).Value.IsLockedOut);
        Assert.True((await Service().UnlockAsync(id)).IsSuccess);
        Assert.False((await Service().GetStaffAsync(id)).Value.IsLockedOut);
    }

    [Fact]
    public async Task Staff_list_excludes_customers()
    {
        await using (var scope = _core.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var renter = new ApplicationUser { UserName = "renter.only@test.local", Email = "renter.only@test.local", FullName = "Renter Only" };
            await users.CreateAsync(renter, "Passw0rdX");
            await users.AddToRoleAsync(renter, AppRoles.Customer);
        }

        var all = (await Service().ListStaffAsync(new StaffFilterDto { Page = new PageRequest(1, 100) })).Value.Items;
        Assert.DoesNotContain(all, u => u.Email == "renter.only@test.local");
        Assert.Contains(all, u => u.Id == _adminId && u.Role == AppRoles.Admin);
    }

    private UserManagementService Service() => _core.CreateScope().ServiceProvider.GetRequiredService<UserManagementService>();

    private async Task<string?> StampAsync(int id)
    {
        await using var scope = _core.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return await users.GetSecurityStampAsync((await users.FindByIdAsync(id.ToString()))!);
    }
}
