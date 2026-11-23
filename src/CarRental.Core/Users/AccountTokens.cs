using System.Buffers.Text;
using System.Text;

namespace CarRental.Core.Users;

/// <summary>URL-safe encoding of Identity tokens for links.</summary>
public static class AccountTokens
{
    public static string Encode(string token) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(token));

    /// <returns>The token, or null when the code is malformed.</returns>
    public static string? TryDecode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(Base64Url.DecodeFromChars(code));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
