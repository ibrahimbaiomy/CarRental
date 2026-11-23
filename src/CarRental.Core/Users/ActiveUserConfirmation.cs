using Microsoft.AspNetCore.Identity;

namespace CarRental.Core.Users;

/// <summary>
/// Used by Identity's sign-in check (<c>SignInManager.CanSignInAsync</c>, enabled by
/// <c>SignIn.RequireConfirmedAccount</c>): an account may sign in only when it is active (D14)
/// and its email is confirmed (D15).
/// </summary>
public sealed class ActiveUserConfirmation : IUserConfirmation<ApplicationUser>
{
    public async Task<bool> IsConfirmedAsync(UserManager<ApplicationUser> manager, ApplicationUser user)
    {
        return user.IsActive && await manager.IsEmailConfirmedAsync(user);
    }
}
