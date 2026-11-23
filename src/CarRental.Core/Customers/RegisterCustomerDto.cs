using System.ComponentModel.DataAnnotations;
using CarRental.Core.Common.Validation;

namespace CarRental.Core.Customers;

/// <summary>Renter self-registration (D15): full name, email, phone and password. License data comes later.</summary>
public class RegisterCustomerDto
{
    [RequiredField]
    [TextLength(200)]
    public string FullName { get; set; } = string.Empty;

    [RequiredField]
    [EmailField]
    [TextLength(256)]
    public string Email { get; set; } = string.Empty;

    [RequiredField]
    [PhoneField]
    public string Phone { get; set; } = string.Empty;

    [RequiredField]
    [TextLength(100, MinimumLength = 8)]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [RequiredField]
    [Matches(nameof(Password))]
    [DataType(DataType.Password)]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public sealed record RegistrationResultDto(int UserId, int CustomerId, bool LinkedExistingCustomer);
