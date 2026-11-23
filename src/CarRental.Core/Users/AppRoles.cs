namespace CarRental.Core.Users;

/// <summary>Role names (D14). Mirrors the permission matrix in Instructions §5.</summary>
public static class AppRoles
{
    public const string Admin = "Admin";
    public const string Operations = "Operations";
    public const string Accountant = "Accountant";
    public const string Reception = "Reception";
    public const string Customer = "Customer";

    /// <summary>All staff roles, for <c>[Authorize(Roles = AppRoles.StaffCsv)]</c>.</summary>
    public const string StaffCsv = Admin + "," + Operations + "," + Accountant + "," + Reception;

    public static readonly IReadOnlyList<string> All = [Admin, Operations, Accountant, Reception, Customer];

    public static readonly IReadOnlyList<string> Staff = [Admin, Operations, Accountant, Reception];
}
