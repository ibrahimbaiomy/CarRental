namespace CarRental.Core.Customers;

/// <summary>License data fields that must be filled before a booking can be confirmed (D16).</summary>
public enum LicenseField
{
    NationalId,
    LicenseNumber,
    LicenseExpiry,
    DateOfBirth,
}

/// <summary>
/// License status shown to staff and the renter (D16). Complete = national ID, license number,
/// license expiry and date of birth are filled in (document photos are not required; staff check the
/// originals at pickup). Expired or under-age is a warning here; Session 4 blocks confirmation.
/// </summary>
public sealed record LicenseStatusDto(
    bool IsComplete,
    IReadOnlyList<LicenseField> Missing,
    bool IsExpired,
    bool IsUnderMinimumAge,
    int MinimumAge);

public static class CustomerLicense
{
    public static LicenseStatusDto Status(
        string? nationalId,
        string? licenseNumber,
        DateOnly? licenseExpiry,
        DateOnly? dateOfBirth,
        DateOnly today,
        int minimumAge)
    {
        var missing = new List<LicenseField>();
        if (string.IsNullOrWhiteSpace(nationalId))
        {
            missing.Add(LicenseField.NationalId);
        }

        if (string.IsNullOrWhiteSpace(licenseNumber))
        {
            missing.Add(LicenseField.LicenseNumber);
        }

        if (licenseExpiry is null)
        {
            missing.Add(LicenseField.LicenseExpiry);
        }

        if (dateOfBirth is null)
        {
            missing.Add(LicenseField.DateOfBirth);
        }

        return new LicenseStatusDto(
            IsComplete: missing.Count == 0,
            Missing: missing,
            IsExpired: licenseExpiry is { } expiry && expiry < today,
            IsUnderMinimumAge: dateOfBirth is { } dob && AgeOn(dob, today) < minimumAge,
            MinimumAge: minimumAge);
    }

    /// <summary>Completed years on <paramref name="day"/> (company-local day, D52).</summary>
    public static int AgeOn(DateOnly dateOfBirth, DateOnly day)
    {
        var age = day.Year - dateOfBirth.Year;
        if (day < dateOfBirth.AddYears(age))
        {
            age--;
        }

        return age;
    }
}
