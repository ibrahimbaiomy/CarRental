using CarRental.Core.Customers;

namespace CarRental.Core.Tests.Customers;

public class CustomerLicenseTests
{
    private static readonly DateOnly Today = new(2026, 11, 26);

    [Fact]
    public void Complete_when_all_four_fields_are_filled()
    {
        var status = CustomerLicense.Status("29001011234567", "L12345", Today.AddYears(1), new DateOnly(1990, 1, 1), Today, 21);

        Assert.True(status.IsComplete);
        Assert.Empty(status.Missing);
        Assert.False(status.IsExpired);
        Assert.False(status.IsUnderMinimumAge);
    }

    [Fact]
    public void Missing_fields_are_listed()
    {
        var status = CustomerLicense.Status(null, " ", null, null, Today, 21);

        Assert.False(status.IsComplete);
        Assert.Equal([LicenseField.NationalId, LicenseField.LicenseNumber, LicenseField.LicenseExpiry, LicenseField.DateOfBirth], status.Missing);
    }

    [Fact]
    public void Expired_license_and_under_age_are_warnings_not_missing_fields()
    {
        var status = CustomerLicense.Status("A12345", "L12345", Today.AddDays(-1), Today.AddYears(-20), Today, 21);

        Assert.True(status.IsComplete);
        Assert.True(status.IsExpired);
        Assert.True(status.IsUnderMinimumAge);
        Assert.Equal(21, status.MinimumAge);
    }

    [Theory]
    [InlineData("2005-11-26", 21)] // birthday today
    [InlineData("2005-11-27", 20)] // birthday tomorrow
    [InlineData("2004-02-29", 22)]
    public void Age_counts_completed_years(string dateOfBirth, int expected)
    {
        Assert.Equal(expected, CustomerLicense.AgeOn(DateOnly.Parse(dateOfBirth), Today));
    }

    [Theory]
    [InlineData(" 2900-101 1234 567 ", "29001011234567")]
    [InlineData("ab-12 cd", "AB12CD")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void Document_numbers_are_normalized(string? input, string? expected)
    {
        Assert.Equal(expected, Customer.NormalizeDocumentNumber(input));
    }

    [Theory]
    [InlineData("+20 100-123 4567", "+201001234567")]
    [InlineData("0100 123", "0100123")]
    public void Phones_are_normalized_for_the_duplicate_warning(string input, string expected)
    {
        Assert.Equal(expected, Customer.NormalizePhone(input));
    }
}
