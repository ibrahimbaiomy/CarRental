namespace CarRental.Core.Customers;

/// <summary>
/// Egyptian national ID (14 digits): digit 1 is the century (2 = 1900s, 3 = 2000s), digits 2-7 are the
/// birth date YYMMDD. Used to fill the date of birth; passports have no such rule and are typed by hand.
/// </summary>
public static class EgyptianNationalId
{
    /// <param name="nationalId">The ID as typed or normalized; spaces and hyphens are ignored.</param>
    /// <returns>True with the birth date when the value is 14 digits with a known century and a real date.</returns>
    public static bool TryGetDateOfBirth(string? nationalId, out DateOnly dateOfBirth)
    {
        dateOfBirth = default;
        var id = Customer.NormalizeDocumentNumber(nationalId);
        if (id is null || id.Length != 14 || !id.All(char.IsAsciiDigit))
        {
            return false;
        }

        var century = id[0] switch
        {
            '2' => 1900,
            '3' => 2000,
            _ => -1,
        };
        if (century < 0)
        {
            return false;
        }

        var year = century + int.Parse(id.AsSpan(1, 2));
        var month = int.Parse(id.AsSpan(3, 2));
        var day = int.Parse(id.AsSpan(5, 2));
        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        dateOfBirth = new DateOnly(year, month, day);
        return true;
    }
}
