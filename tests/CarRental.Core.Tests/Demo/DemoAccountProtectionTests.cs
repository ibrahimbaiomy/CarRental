using CarRental.Core.Customers;
using CarRental.Core.Data.Seed;
using CarRental.Core.Demo;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Demo;

/// <summary>D53: on the demo no visitor can change a shared account in a way that locks out the next one.</summary>
public class DemoAccountProtectionTests : IClassFixture<DemoFixture>
{
    private readonly CoreServicesFixture _core;

    public DemoAccountProtectionTests(DemoFixture fixture)
    {
        _core = fixture.Core;
    }

    public static TheoryData<string> SharedAccounts => [.. AppRoles.All.Select(r => $"demo-{r.ToLowerInvariant()}@example.com")];

    [Theory]
    [MemberData(nameof(SharedAccounts))]
    public async Task A_shared_account_keeps_its_password_role_email_and_access(string email)
    {
        await using var scope = _core.CreateScope();
        var actions = await AccountActions.AsVisitorAdminAsync(_core, scope);
        var before = await actions.SnapshotAsync(email);

        Assert.Equal(UserErrors.DemoAccountProtected, await actions.DeactivateAsync(email));
        Assert.Equal(UserErrors.DemoAccountProtected, await actions.RequestResetAsync(email.ToUpperInvariant()));
        Assert.Equal(UserErrors.DemoAccountProtected, await actions.ResetPasswordAsync(email)); // even with a valid link
        if (email.Contains("customer", StringComparison.Ordinal))
        {
            Assert.Equal(UserErrors.DemoAccountProtected, await actions.DeactivateRenterAsync(email));
            Assert.Equal(UserErrors.DemoAccountProtected, await actions.EditCustomerAsync(email, name: "Renamed"));
            Assert.Equal(UserErrors.DemoAccountProtected, await actions.EditOwnProfileAsync(email, name: "Renamed"));
        }
        else
        {
            Assert.Equal(UserErrors.DemoAccountProtected, await actions.ChangeRoleAsync(email));
            Assert.Equal(UserErrors.DemoAccountProtected, await actions.RenameStaffAsync(email));
            Assert.Equal(UserErrors.DemoAccountProtected, await actions.SendResetFromStaffScreenAsync(email));
        }

        Assert.Equal(before, await actions.SnapshotAsync(email));
        Assert.True(await actions.HasPasswordAsync(email, DemoFixture.Password));
    }

    [Fact]
    public async Task The_demo_renter_can_still_edit_the_rest_of_the_profile()
    {
        const string email = "demo-customer@example.com";
        await using var scope = _core.CreateScope();
        var actions = await AccountActions.AsVisitorAdminAsync(_core, scope);
        Assert.Null(await actions.EditOwnProfileAsync(email, phone: "01099999901"));
        Assert.Null(await actions.EditCustomerAsync(email, phone: "01099999902"));
    }

    [Fact]
    public async Task Accounts_that_visitors_create_on_the_demo_work_as_usual()
    {
        await using var scope = _core.CreateScope();
        var actions = await AccountActions.AsVisitorAdminAsync(_core, scope);
        await actions.CreateAsync("visitor.staff@visitor.test", AppRoles.Reception);
        await actions.AssertEverythingWorksAsync("visitor.staff@visitor.test");
        await actions.AssertRenterCanBeRenamedAsync("visitor.renter@visitor.test");
    }
}

/// <summary>Outside the demo nothing is protected, even for the same email addresses.</summary>
public class ClientAccountsAreNotProtectedTests
{
    [Theory]
    [InlineData("true", false)] // Demo:Seed left on by mistake, but the database was not filled by the seed
    [InlineData("false", true)] // a demo database running without demo mode
    [InlineData(null, false)]   // a client site
    public async Task The_same_accounts_can_be_changed(string? seedFlag, bool marker)
    {
        var core = new CoreServicesFixture();
        core.Settings[DemoSeeder.SeedFlag] = seedFlag;
        await core.InitializeAsync();
        try
        {
            await using var scope = core.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(isDevelopment: false);
            await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
            if (marker)
            {
                await using var db = await core.CreateDbContextAsync();
                db.AppSettings.Add(new CarRental.Core.Settings.AppSetting { Key = DemoSeeder.MarkerKey, Value = "x" });
                await db.SaveChangesAsync();
            }

            var actions = await AccountActions.AsVisitorAdminAsync(core, scope);
            await actions.CreateAsync("demo-operations@example.com", AppRoles.Operations);
            await actions.AssertEverythingWorksAsync("demo-operations@example.com");
            await actions.AssertRenterCanBeRenamedAsync("demo-customer@example.com");
        }
        finally
        {
            await core.DisposeAsync();
        }
    }
}

/// <summary>Every account change the app offers, done by an Admin other than the target. Returns the error code or null.</summary>
internal sealed class AccountActions
{
    private const string NewPassword = "Changed-Passw0rd";

    private readonly CoreServicesFixture _core;
    private readonly IServiceProvider _services;

    private AccountActions(CoreServicesFixture core, IServiceProvider services)
    {
        _core = core;
        _services = services;
    }

    private UserManager<ApplicationUser> Users => _services.GetRequiredService<UserManager<ApplicationUser>>();

    private UserManagementService Management => _services.GetRequiredService<UserManagementService>();

    private UserAccountService Accounts => _services.GetRequiredService<UserAccountService>();

    private AccountEmailService Emails => _services.GetRequiredService<AccountEmailService>();

    /// <summary>Signs in as an Admin a visitor could have invited.</summary>
    public static async Task<AccountActions> AsVisitorAdminAsync(CoreServicesFixture core, AsyncServiceScope scope)
    {
        var actions = new AccountActions(core, scope.ServiceProvider);
        var admin = await actions.CreateAsync($"admin.{Guid.NewGuid():N}@visitor.test", AppRoles.Admin);
        core.CurrentUser.ActAs(admin, [AppRoles.Admin]);
        return actions;
    }

    public async Task<int> CreateAsync(string email, string role)
    {
        var user = new ApplicationUser { UserName = email, Email = email, FullName = "Test", EmailConfirmed = true, IsActive = true };
        Assert.True((await Users.CreateAsync(user, "First-Passw0rd")).Succeeded);
        Assert.True((await Users.AddToRoleAsync(user, role)).Succeeded);
        return user.Id;
    }

    public async Task AssertEverythingWorksAsync(string email)
    {
        Assert.Null(await ChangeRoleAsync(email));
        Assert.Null(await RenameStaffAsync(email));
        Assert.Contains("Renamed", await SnapshotAsync(email), StringComparison.Ordinal);
        Assert.Null(await RequestResetAsync(email));
        Assert.Null(await SendResetFromStaffScreenAsync(email));
        Assert.Null(await ResetPasswordAsync(email));
        Assert.True(await HasPasswordAsync(email, NewPassword));
        Assert.Null(await DeactivateAsync(email));
        Assert.Contains("IsActive=False", await SnapshotAsync(email), StringComparison.Ordinal);
    }

    /// <summary>Registers a renter, then renames them from the customers screen and from their own profile.</summary>
    public async Task AssertRenterCanBeRenamedAsync(string email)
    {
        Assert.True((await _services.GetRequiredService<CustomerRegistrationService>().RegisterAsync(new RegisterCustomerDto
        {
            FullName = "Renter",
            Email = email,
            Phone = "01088888801",
            Password = "First-Passw0rd",
            ConfirmPassword = "First-Passw0rd",
        }, "en")).IsSuccess);
        Assert.Null(await EditCustomerAsync(email, name: "Renamed by staff"));
        Assert.Contains("Renamed by staff", await SnapshotAsync(email), StringComparison.Ordinal);
        Assert.Null(await EditOwnProfileAsync(email, name: "Renamed by renter"));
        Assert.Contains("Renamed by renter", await SnapshotAsync(email), StringComparison.Ordinal);
    }

    public async Task<string?> RenameStaffAsync(string email)
    {
        var dto = (await Management.GetStaffAsync((await FindAsync(email)).Id)).Value;
        dto.FullName = "Renamed";
        return Code(await Management.UpdateStaffAsync(dto));
    }

    public async Task<string?> EditCustomerAsync(string email, string? name = null, string? phone = null)
    {
        var customers = _services.GetRequiredService<CustomerService>();
        var form = (await customers.GetAsync(await CustomerIdAsync(email))).Value.Form;
        form.FullName = name ?? form.FullName;
        form.Phone = phone ?? form.Phone;
        return Code(await customers.SaveAsync(form));
    }

    /// <summary>As the renter, then back to the Admin.</summary>
    public async Task<string?> EditOwnProfileAsync(string email, string? name = null, string? phone = null)
    {
        var admin = _core.CurrentUser.UserId!.Value;
        _core.CurrentUser.ActAs((await FindAsync(email)).Id, [AppRoles.Customer]);
        try
        {
            var profile = _services.GetRequiredService<CustomerSelfService>();
            var form = (await profile.GetAsync()).Value.Form;
            form.FullName = name ?? form.FullName;
            form.Phone = phone ?? form.Phone;
            return Code(await profile.UpdateAsync(form));
        }
        finally
        {
            _core.CurrentUser.ActAs(admin, [AppRoles.Admin]);
        }
    }

    private async Task<int> CustomerIdAsync(string email)
    {
        var userId = (await FindAsync(email)).Id;
        await using var db = await _core.CreateDbContextAsync();
        return await db.Customers.Where(c => c.ApplicationUserId == userId).Select(c => c.Id).SingleAsync();
    }

    public async Task<string?> DeactivateAsync(string email) =>
        Code(await Accounts.SetActiveAsync((await FindAsync(email)).Id, isActive: false));

    public async Task<string?> DeactivateRenterAsync(string email) =>
        Code(await _services.GetRequiredService<CustomerService>().SetAccountActiveAsync(await CustomerIdAsync(email), active: false));

    public async Task<string?> ChangeRoleAsync(string email)
    {
        var dto = (await Management.GetStaffAsync((await FindAsync(email)).Id)).Value;
        dto.Role = dto.Role == AppRoles.Reception ? AppRoles.Accountant : AppRoles.Reception;
        return Code(await Management.UpdateStaffAsync(dto));
    }

    public async Task<string?> RequestResetAsync(string email) =>
        Code(await Emails.SendPasswordResetAsync(new EmailOnlyDto { Email = email }, "en"));

    public async Task<string?> SendResetFromStaffScreenAsync(string email) =>
        Code(await Management.SendPasswordEmailAsync((await FindAsync(email)).Id, "en"));

    public async Task<string?> ResetPasswordAsync(string email) =>
        Code(await Emails.ResetPasswordAsync(new ResetPasswordDto
        {
            Email = email,
            Code = AccountTokens.Encode(await Users.GeneratePasswordResetTokenAsync(await FindAsync(email))),
            Password = NewPassword,
            ConfirmPassword = NewPassword,
        }));

    public async Task<bool> HasPasswordAsync(string email, string password) => await Users.CheckPasswordAsync(await FindAsync(email), password);

    /// <summary>Everything the protection covers, read fresh from the database.</summary>
    public async Task<string> SnapshotAsync(string email)
    {
        var user = await FindAsync(email);
        await using var db = await _core.CreateDbContextAsync();
        var roles = await db.UserRoles.Where(r => r.UserId == user.Id).Select(r => r.RoleId).ToListAsync();
        var customerName = await db.Customers.Where(c => c.ApplicationUserId == user.Id).Select(c => c.FullName).SingleOrDefaultAsync();
        return $"{user.FullName}|{customerName}|{user.Email}|{user.PasswordHash}|{user.SecurityStamp}|{user.TwoFactorEnabled}|IsActive={user.IsActive}|{string.Join(',', roles)}";
    }

    /// <summary>A fresh read: the services change users in scopes of their own.</summary>
    private async Task<ApplicationUser> FindAsync(string email)
    {
        await using var db = await _core.CreateDbContextAsync();
        var id = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
        _services.GetRequiredService<CarRental.Core.Data.AppDbContext>().ChangeTracker.Clear();
        return (await Users.FindByIdAsync(id.ToString(System.Globalization.CultureInfo.InvariantCulture)))!;
    }

    private static string? Code(CarRental.Core.Common.Result result) => result.IsSuccess ? null : result.Errors.Single().Code;
}
