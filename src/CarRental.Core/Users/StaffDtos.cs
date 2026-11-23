using CarRental.Core.Common;
using CarRental.Core.Common.Validation;

namespace CarRental.Core.Users;

public sealed class StaffFilterDto
{
    public string? Search { get; set; }

    public bool IncludeInactive { get; set; } = true;

    public PageRequest Page { get; set; } = new();
}

/// <param name="HasPassword">False until the invited user sets a password.</param>
public sealed record StaffListDto(
    int Id,
    string FullName,
    string Email,
    string Role,
    bool IsActive,
    bool IsLockedOut,
    bool HasPassword);

public class StaffCreateDto
{
    [RequiredField]
    [TextLength(200)]
    public string FullName { get; set; } = string.Empty;

    [RequiredField]
    [EmailField]
    [TextLength(256)]
    public string Email { get; set; } = string.Empty;

    [RequiredField]
    public string Role { get; set; } = AppRoles.Reception;
}

public class StaffEditDto
{
    public int Id { get; set; }

    [RequiredField]
    [TextLength(200)]
    public string FullName { get; set; } = string.Empty;

    /// <summary>Read only on the form.</summary>
    public string Email { get; set; } = string.Empty;

    [RequiredField]
    public string Role { get; set; } = string.Empty;

    public bool IsActive { get; set; }

    public bool IsLockedOut { get; set; }

    public bool HasPassword { get; set; }

    /// <summary>Identity concurrency token: a stale edit is rejected.</summary>
    public string? ConcurrencyStamp { get; set; }
}
