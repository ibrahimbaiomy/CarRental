using CarRental.Core.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Users;

/// <summary>
/// Identity rules shared by the web app and the tests (D14, D15, D18).
/// The host adds sign-in and token providers on the returned builder.
/// </summary>
public static class IdentitySetup
{
    public static IdentityBuilder AddCoreIdentity(this IServiceCollection services)
    {
        services.AddScoped<IUserConfirmation<ApplicationUser>, ActiveUserConfirmation>();

        return services
            .AddIdentityCore<ApplicationUser>(Configure)
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>();
    }

    private static void Configure(IdentityOptions options)
    {
        // Username = email; confirmed email and an active account are required to sign in.
        options.User.RequireUniqueEmail = true;
        options.SignIn.RequireConfirmedEmail = true;
        options.SignIn.RequireConfirmedAccount = true;

        // Password policy (D18).
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequiredUniqueChars = 4;

        // Lockout (D18).
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    }
}
