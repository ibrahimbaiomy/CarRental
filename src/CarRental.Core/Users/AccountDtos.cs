using System.ComponentModel.DataAnnotations;
using CarRental.Core.Common.Validation;

namespace CarRental.Core.Users;

public class LoginDto
{
    [RequiredField]
    [EmailField]
    [TextLength(256)]
    public string Email { get; set; } = string.Empty;

    [RequiredField]
    [TextLength(100)]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    public bool RememberMe { get; set; }
}

public class EmailOnlyDto
{
    [RequiredField]
    [EmailField]
    [TextLength(256)]
    public string Email { get; set; } = string.Empty;
}

public class ResetPasswordDto
{
    [RequiredField]
    [EmailField]
    [TextLength(256)]
    public string Email { get; set; } = string.Empty;

    [RequiredField]
    [TextLength(100, MinimumLength = 8)]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [RequiredField]
    [Matches(nameof(Password))]
    [DataType(DataType.Password)]
    public string ConfirmPassword { get; set; } = string.Empty;

    /// <summary>The encoded code from the link.</summary>
    [RequiredField]
    public string Code { get; set; } = string.Empty;
}
