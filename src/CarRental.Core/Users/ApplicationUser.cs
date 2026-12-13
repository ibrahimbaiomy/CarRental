using Microsoft.AspNetCore.Identity;

namespace CarRental.Core.Users;

/// <summary>
/// Login account (D15). Never deleted: deactivated with <see cref="IsActive"/> (D8, D14).
/// Business data about renters lives on <c>Customer</c>.
/// </summary>
public class ApplicationUser : IdentityUser<int>
{
    private string _fullName = string.Empty;

    public string FullName
    {
        get => _fullName;
        set
        {
            _fullName = value;
            SearchName = CarRental.Core.Common.ArabicSearch.Normalize(value);
        }
    }

    /// <summary>Search key of <see cref="FullName"/> (D68, <see cref="CarRental.Core.Common.ArabicSearch"/>), kept in step by the setter.</summary>
    public string SearchName { get; private set; } = string.Empty;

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
