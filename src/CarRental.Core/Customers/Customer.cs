using CarRental.Core.Common;
using CarRental.Core.Users;

namespace CarRental.Core.Customers;

/// <summary>
/// Business data about a renter (D13). The login is <see cref="ApplicationUser"/>, linked optionally
/// through <see cref="ApplicationUserId"/> so staff can book for people without an account.
/// </summary>
public class Customer : BaseEntity<int>
{
    public string FullName { get; set; } = string.Empty;

    /// <summary>Required for every customer.</summary>
    public string Phone { get; set; } = string.Empty;

    /// <summary>Optional. Set through <see cref="SetEmail"/> so <see cref="NormalizedEmail"/> stays in sync.</summary>
    public string? Email { get; private set; }

    /// <summary>Trimmed, upper-invariant email; carries the filtered unique index (D49).</summary>
    public string? NormalizedEmail { get; private set; }

    public string? NationalId { get; set; }

    public string? LicenseNumber { get; set; }

    public DateOnly? LicenseExpiry { get; set; }

    public DateOnly? DateOfBirth { get; set; }

    /// <summary>"ar" or "en"; drives the language of emails and messages (D21).</summary>
    public string PreferredLanguage { get; set; } = Languages.Arabic;

    public bool IsBlacklisted { get; set; }

    public string? Notes { get; set; }

    public int? ApplicationUserId { get; set; }

    public ApplicationUser? ApplicationUser { get; set; }

    public void SetEmail(string? email)
    {
        Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        NormalizedEmail = NormalizeEmail(email);
    }

    /// <summary>D49: trimmed, case-insensitive (upper invariant); null when empty.</summary>
    public static string? NormalizeEmail(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToUpperInvariant();
}

public static class Languages
{
    public const string Arabic = "ar";
    public const string English = "en";

    public static string OrDefault(string? language) =>
        language is Arabic or English ? language : Arabic;
}
