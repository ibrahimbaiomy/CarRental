using CarRental.Core.Common;
using CarRental.Core.Data.Seed;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Users;

public sealed class SeededCoreFixture : IAsyncLifetime
{
    public const string AdminEmail = "admin@test.local";

    public CoreServicesFixture Core { get; } = new();

    public async Task InitializeAsync()
    {
        Core.Settings["Seed:Admin:Email"] = AdminEmail;
        Core.Settings["Seed:Admin:Password"] = "Adm1nPassw0rd";
        Core.Settings["Dev:SeedRoleUsers"] = "true";
        Core.Settings["Dev:RoleUsersPassword"] = "DevPassw0rd1";
        await Core.InitializeAsync();
    }

    public Task DisposeAsync() => Core.DisposeAsync();
}

public class UserAccountTests : IClassFixture<SeededCoreFixture>
{
    private readonly CoreServicesFixture _core;

    public UserAccountTests(SeededCoreFixture fixture)
    {
        _core = fixture.Core;
    }

    [Fact]
    public async Task Seeder_creates_roles_and_first_admin_once()
    {
        await SeedAsync(isDevelopment: false);
        await SeedAsync(isDevelopment: false);

        await using var scope = _core.CreateScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        foreach (var role in AppRoles.All)
        {
            Assert.True(await roles.RoleExistsAsync(role));
        }

        var admins = await users.GetUsersInRoleAsync(AppRoles.Admin);
        var admin = Assert.Single(admins, a => a.Email == SeededCoreFixture.AdminEmail);
        Assert.True(admin.EmailConfirmed);
        Assert.True(admin.IsActive);
    }

    [Fact]
    public async Task Dev_role_users_are_seeded_only_in_development()
    {
        await SeedAsync(isDevelopment: false);
        await using (var scope = _core.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.Null(await users.FindByEmailAsync("reception@carrental.local"));
        }

        await SeedAsync(isDevelopment: true);
        await using (var scope = _core.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            foreach (var role in AppRoles.Staff)
            {
                var user = await users.FindByEmailAsync($"{role.ToLowerInvariant()}@carrental.local");
                Assert.NotNull(user);
                Assert.True(await users.IsInRoleAsync(user, role));
            }

            Assert.Empty(await users.GetUsersInRoleAsync(AppRoles.Customer));
        }
    }

    [Fact]
    public async Task Sign_in_confirmation_requires_active_account_and_confirmed_email()
    {
        await using var scope = _core.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var confirmation = scope.ServiceProvider.GetRequiredService<IUserConfirmation<ApplicationUser>>();

        var user = await CreateUserAsync(users, "confirm@test.local");
        Assert.False(await confirmation.IsConfirmedAsync(users, user)); // email not confirmed

        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        Assert.True(await confirmation.IsConfirmedAsync(users, user));

        user.IsActive = false;
        await users.UpdateAsync(user);
        Assert.False(await confirmation.IsConfirmedAsync(users, user)); // inactive
    }

    [Fact]
    public async Task Admin_deactivation_sets_inactive_and_changes_security_stamp()
    {
        int userId;
        string? stampBefore;
        await using (var scope = _core.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await CreateUserAsync(users, "deactivate@test.local");
            userId = user.Id;
            stampBefore = await users.GetSecurityStampAsync(user);
        }

        _core.CurrentUser.UserId = 999;
        _core.CurrentUser.SetRoles(AppRoles.Admin);
        await using (var scope = _core.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<UserAccountService>();
            var result = await service.SetActiveAsync(userId, isActive: false);
            Assert.True(result.IsSuccess);
        }

        await using (var scope = _core.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByIdAsync(userId.ToString());
            Assert.False(user!.IsActive);
            Assert.NotEqual(stampBefore, await users.GetSecurityStampAsync(user));
        }
    }

    [Fact]
    public async Task Non_admin_cannot_deactivate_and_admin_cannot_deactivate_self()
    {
        await using var scope = _core.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<UserAccountService>();

        _core.CurrentUser.UserId = 5;
        _core.CurrentUser.SetRoles(AppRoles.Operations);
        var forbidden = await service.SetActiveAsync(1, isActive: false);
        Assert.Equal(CommonErrors.Forbidden, forbidden.Errors.Single().Code);

        _core.CurrentUser.SetRoles(AppRoles.Admin);
        var self = await service.SetActiveAsync(5, isActive: false);
        Assert.Equal(UserErrors.CannotDeactivateSelf, self.Errors.Single().Code);
    }

    private async Task SeedAsync(bool isDevelopment)
    {
        await using var scope = _core.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(isDevelopment);
    }

    private static async Task<ApplicationUser> CreateUserAsync(UserManager<ApplicationUser> users, string email)
    {
        var user = new ApplicationUser { UserName = email, Email = email, FullName = email };
        var result = await users.CreateAsync(user, "Passw0rdX");
        Assert.True(result.Succeeded);
        return user;
    }
}
