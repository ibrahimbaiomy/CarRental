using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CarRental.Core.Data.Seed;

/// <summary>
/// Seeds roles, the first Admin (D38) and, in Development only, one user per staff role.
/// Idempotent: safe to run at every startup. Credentials come from user-secrets / environment, never source.
/// </summary>
public class IdentitySeeder
{
    public const string AdminSection = "Seed:Admin";
    public const string DevRoleUsersFlag = "Dev:SeedRoleUsers";
    public const string DevRoleUsersPassword = "Dev:RoleUsersPassword";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<IdentitySeeder> _logger;

    public IdentitySeeder(IServiceScopeFactory scopeFactory, IConfiguration configuration, ILogger<IdentitySeeder> logger)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
    }

    /// <param name="isDevelopment">Dev role users are created only when true and <c>Dev:SeedRoleUsers</c> is set.</param>
    public async Task SeedAsync(bool isDevelopment)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        foreach (var role in AppRoles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                Ensure(await roleManager.CreateAsync(new ApplicationRole(role)), $"create role {role}");
            }
        }

        await SeedFirstAdminAsync(userManager);

        if (isDevelopment && _configuration.GetValue<bool>(DevRoleUsersFlag))
        {
            await SeedDevRoleUsersAsync(userManager);
        }
    }

    private async Task SeedFirstAdminAsync(UserManager<ApplicationUser> userManager)
    {
        if ((await userManager.GetUsersInRoleAsync(AppRoles.Admin)).Count > 0)
        {
            return;
        }

        var section = _configuration.GetSection(AdminSection);
        var email = section["Email"];
        var password = section["Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            _logger.LogWarning("No Admin user exists and {Section}:Email / {Section}:Password are not set; first Admin not seeded", AdminSection, AdminSection);
            return;
        }

        await CreateUserAsync(userManager, email, password, section["FullName"] ?? "Administrator", AppRoles.Admin);
        _logger.LogInformation("First Admin user seeded");
    }

    private async Task SeedDevRoleUsersAsync(UserManager<ApplicationUser> userManager)
    {
        var password = _configuration[DevRoleUsersPassword];
        if (string.IsNullOrWhiteSpace(password))
        {
            _logger.LogWarning("{Flag} is on but {Password} is not set; dev role users not seeded", DevRoleUsersFlag, DevRoleUsersPassword);
            return;
        }

        foreach (var role in AppRoles.Staff)
        {
            var email = $"{role.ToLowerInvariant()}@carrental.local";
            if (await userManager.FindByEmailAsync(email) is null)
            {
                await CreateUserAsync(userManager, email, password, $"Dev {role}", role);
                _logger.LogInformation("Dev user for role {Role} seeded", role);
            }
        }
    }

    internal static async Task<ApplicationUser> CreateUserAsync(UserManager<ApplicationUser> userManager, string email, string password, string fullName, string role)
    {
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = fullName,
            EmailConfirmed = true,
            IsActive = true,
        };

        Ensure(await userManager.CreateAsync(user, password), $"create user for role {role}");
        Ensure(await userManager.AddToRoleAsync(user, role), $"add role {role}");
        return user;
    }

    internal static void Ensure(IdentityResult result, string action)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Seeding failed to {action}: {string.Join(", ", result.Errors.Select(e => e.Code))}");
        }
    }
}
