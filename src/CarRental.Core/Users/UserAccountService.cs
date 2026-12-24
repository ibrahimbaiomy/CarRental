using CarRental.Core.Common;
using CarRental.Core.Demo;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Users;

public static class UserErrors
{
    public const string CannotDeactivateSelf = "Users.CannotDeactivateSelf";
    public const string InactiveUser = "Users.InactiveUser";

    /// <summary>A shared account of the public demo (D53).</summary>
    public const string DemoAccountProtected = "Users.DemoAccountProtected";
}

/// <summary>
/// Account operations on staff and renter logins (D14). Identity calls run in a DI scope per operation
/// so the Identity store context is short-lived even when called from a Blazor circuit (D46g).
/// </summary>
public class UserAccountService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ICurrentUser _currentUser;
    private readonly DemoMode _demoMode;

    public UserAccountService(IServiceScopeFactory scopeFactory, ICurrentUser currentUser, DemoMode demoMode)
    {
        _demoMode = demoMode;
        _scopeFactory = scopeFactory;
        _currentUser = currentUser;
    }

    /// <summary>
    /// Activates or deactivates an account (Admin only). Deactivation updates the security stamp,
    /// so open cookie sessions and Blazor circuits end at the next revalidation (D14).
    /// </summary>
    public async Task<Result> SetActiveAsync(int userId, bool isActive)
    {
        if (!_currentUser.IsInRole(AppRoles.Admin))
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        if (!isActive && _currentUser.UserId == userId)
        {
            return Result.Failure(UserErrors.CannotDeactivateSelf);
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByIdAsync(userId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (user is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        if (user.IsActive == isActive)
        {
            return Result.Success();
        }

        if (!isActive && await _demoMode.IsProtectedAccountAsync(user.Email))
        {
            return Result.Failure(UserErrors.DemoAccountProtected);
        }

        // D14: at least one active Admin must always remain.
        if (!isActive && await userManager.IsInRoleAsync(user, AppRoles.Admin)
            && await UserManagementService.CountActiveAdminsAsync(userManager) <= 1)
        {
            return Result.Failure(StaffErrors.LastActiveAdmin);
        }

        user.IsActive = isActive;
        var update = await userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            return update.ToResult();
        }

        // Invalidates existing sessions (cookie and circuit revalidation compare the stamp).
        var stamp = await userManager.UpdateSecurityStampAsync(user);
        return stamp.ToResult();
    }
}

public static class IdentityResultExtensions
{
    /// <summary>Maps Identity errors to <see cref="Result"/> codes (<c>Identity.{Code}</c>).</summary>
    public static Result ToResult(this IdentityResult result) =>
        result.Succeeded
            ? Result.Success()
            : Result.Failure(result.Errors.Select(e => new Error($"Identity.{e.Code}")));
}
