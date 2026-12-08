namespace CarRental.Web.Infrastructure.Bookings;

/// <summary>
/// The "Contact us" link on /book: a wa.me chat with the company phone (Settings → Company) and a prefilled
/// message. wa.me needs the number in international form, digits only: "+" or "00" is dropped, and a local
/// Egyptian mobile number (11 digits starting with 0) gets the country code 20. No usable phone, no link.
/// </summary>
public static class WhatsAppLink
{
    public static string? For(string? phone, string message)
    {
        var number = Number(phone);
        return number is null ? null : $"https://wa.me/{number}?text={Uri.EscapeDataString(message)}";
    }

    public static string? Number(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
        {
            return null;
        }

        var digits = new string(phone.Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("00", StringComparison.Ordinal))
        {
            digits = digits[2..];
        }
        else if (digits.Length == 11 && digits[0] == '0')
        {
            digits = "20" + digits[1..];
        }

        return digits.Length is >= 8 and <= 15 ? digits : null;
    }
}
