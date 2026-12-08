using CarRental.Core.Common;
using CarRental.Core.Users;

namespace CarRental.Core.Customers;

/// <summary>
/// Business data about a renter (D13). The login is <see cref="ApplicationUser"/>, linked optionally
/// through <see cref="ApplicationUserId"/> so staff can book for people without an account.
/// </summary>
public class Customer : BaseEntity<int>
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

    /// <summary>Required for every customer.</summary>
    public string Phone { get; set; } = string.Empty;

    /// <summary>Optional. Set through <see cref="SetEmail"/> so <see cref="NormalizedEmail"/> stays in sync.</summary>
    public string? Email { get; private set; }

    /// <summary>Trimmed, upper-invariant email; carries the filtered unique index (D49).</summary>
    public string? NormalizedEmail { get; private set; }

    /// <summary>National ID or passport number, stored normalized (<see cref="NormalizeDocumentNumber"/>); unique when present (D49).</summary>
    public string? NationalId { get; set; }

    /// <summary>Driving license number, stored normalized; unique when present (D49).</summary>
    public string? LicenseNumber { get; set; }

    public DateOnly? LicenseExpiry { get; set; }

    public DateOnly? DateOfBirth { get; set; }

    /// <summary>"ar" or "en"; drives the language of emails and messages (D21).</summary>
    public string PreferredLanguage { get; set; } = Languages.Arabic;

    /// <summary>Set by Admin/Operations with a reason; never shown to the renter; blocks confirmation (D16).</summary>
    public bool IsBlacklisted { get; set; }

    public string? BlacklistReason { get; set; }

    public DateTimeOffset? BlacklistedAt { get; set; }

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

    /// <summary>
    /// National ID / passport and license numbers: spaces and hyphens removed, upper-invariant; null when
    /// empty. Stored this way so the unique indexes compare like for like (D49).
    /// </summary>
    public static string? NormalizeDocumentNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = string.Concat(value.Where(c => !char.IsWhiteSpace(c) && c != '-')).ToUpperInvariant();
        return normalized.Length == 0 ? null : normalized;
    }

    /// <summary>Digits and a leading "+" only, for the duplicate-phone warning (D49).</summary>
    public static string NormalizePhone(string? phone) =>
        string.Concat((phone ?? string.Empty).Where(c => char.IsAsciiDigit(c) || c == '+'));
}

public static class Languages
{
    public const string Arabic = "ar";
    public const string English = "en";

    public static string OrDefault(string? language) =>
        language is Arabic or English ? language : Arabic;

    public static bool IsSupported(string? language) => language is Arabic or English;
}
