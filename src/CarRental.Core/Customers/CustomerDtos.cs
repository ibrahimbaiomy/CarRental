using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Common.Validation;

namespace CarRental.Core.Customers;

public sealed class CustomerFilterDto
{
    /// <summary>Matches name, phone, email, national ID or license number.</summary>
    public string? Search { get; set; }

    public bool BlacklistedOnly { get; set; }

    public PageRequest Page { get; set; } = new();
}

public sealed record CustomerListDto(
    int Id,
    string FullName,
    string Phone,
    string? Email,
    string? NationalId,
    bool HasAccount,
    bool IsBlacklisted,
    bool LicenseComplete,
    bool AccountInactive = false);

/// <summary>Staff create/edit form (D13, D49). Shape checks here; duplicates and formats in the service.</summary>
public class CustomerEditDto
{
    public int Id { get; set; }

    [RequiredField]
    [TextLength(200)]
    public string FullName { get; set; } = string.Empty;

    [RequiredField]
    [PhoneField]
    public string Phone { get; set; } = string.Empty;

    /// <summary>Optional; read-only when the customer has an account (it is the login).</summary>
    [EmailField]
    [TextLength(256)]
    public string? Email { get; set; }

    [TextLength(30)]
    public string? NationalId { get; set; }

    [TextLength(30)]
    public string? LicenseNumber { get; set; }

    public DateOnly? LicenseExpiry { get; set; }

    public DateOnly? DateOfBirth { get; set; }

    [RequiredField]
    public string PreferredLanguage { get; set; } = Languages.Arabic;

    [TextLength(2000)]
    public string? Notes { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>Everything the staff modal shows besides the form.</summary>
public sealed record CustomerDetailsDto(
    CustomerEditDto Form,
    bool HasAccount,
    bool? AccountActive,
    bool IsBlacklisted,
    string? BlacklistReason,
    DateTimeOffset? BlacklistedAt,
    LicenseStatusDto License,
    IReadOnlyList<AttachmentDto> Documents);

/// <summary>An existing customer that collides with the form (D49: "the existing customer is shown").</summary>
public sealed record CustomerMatchDto(int Id, string FullName, string Phone, string? Email, CustomerMatchField Field);

public enum CustomerMatchField
{
    Email,
    NationalId,
    LicenseNumber,
    Phone,
}
