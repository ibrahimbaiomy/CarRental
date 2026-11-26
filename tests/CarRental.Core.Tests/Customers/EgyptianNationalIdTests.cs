using CarRental.Core.Customers;

namespace CarRental.Core.Tests.Customers;

public class EgyptianNationalIdTests
{
    [Theory]
    [InlineData("29001011234567", "1990-01-01")] // 2 = 1900s
    [InlineData("30512311234567", "2005-12-31")] // 3 = 2000s
    [InlineData("30002291234567", "2000-02-29")] // leap day
    [InlineData("2 900101-1234 567", "1990-01-01")] // spaces and hyphens ignored
    public void Valid_ids_give_the_birth_date(string id, string expected)
    {
        Assert.True(EgyptianNationalId.TryGetDateOfBirth(id, out var dob));
        Assert.Equal(DateOnly.Parse(expected), dob);
    }

    [Theory]
    [InlineData("29013011234567")] // month 13
    [InlineData("29002301234567")] // 30 February
    [InlineData("29900291234567")] // 29 February 1999 (not a leap year)
    [InlineData("29001001234567")] // day 00
    public void Invalid_dates_are_rejected(string id)
    {
        Assert.False(EgyptianNationalId.TryGetDateOfBirth(id, out _));
    }

    [Theory]
    [InlineData("19001011234567")]
    [InlineData("49001011234567")]
    [InlineData("09001011234567")]
    public void Unknown_century_digit_is_rejected(string id)
    {
        Assert.False(EgyptianNationalId.TryGetDateOfBirth(id, out _));
    }

    [Theory]
    [InlineData("2900101123456")] // 13 digits
    [InlineData("290010112345678")] // 15 digits
    [InlineData("A1234567")] // passport
    [InlineData("2900101123456X")]
    [InlineData("")]
    [InlineData(null)]
    public void Not_a_14_digit_id_gives_nothing(string? id)
    {
        Assert.False(EgyptianNationalId.TryGetDateOfBirth(id, out _));
    }
}
