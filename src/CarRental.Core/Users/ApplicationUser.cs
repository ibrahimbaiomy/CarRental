using Microsoft.AspNetCore.Identity;

namespace CarRental.Core.Users;

/// <summary>
/// Login account (D13). Never deleted: deactivated with <see cref="IsActive"/> (D8, D14).
/// Business data about renters lives on <c>Customer</c>.
/// </summary>
public class ApplicationUser : IdentityUser<int>
{
    public string FullName { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
}

public class ApplicationRole : IdentityRole<int>
{
    public ApplicationRole()
    {
    }

    public ApplicationRole(string roleName)
        : base(roleName)
    {
    }
}
