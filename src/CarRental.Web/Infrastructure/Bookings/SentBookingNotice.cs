using Microsoft.AspNetCore.DataProtection;

namespace CarRental.Web.Infrastructure.Bookings;

/// <summary>
/// The one-time "request sent" message after /book (D48): nothing goes in the URL. /book stores the booking
/// number in a short-lived, protected, HttpOnly cookie scoped to /my/bookings; that page takes it once on
/// its server render (reads and deletes it), so a reload or a later visit shows no message.
/// </summary>
public static class SentBookingNotice
{
    public const string CookieName = "CarRental.BookingSent";
    public const string CookiePath = "/my/bookings";

    private const string Purpose = "CarRental.BookingSentNotice";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    public static void Set(HttpContext context, string bookingNumber)
    {
        var protector = Protector(context).ToTimeLimitedDataProtector();
        context.Response.Cookies.Append(CookieName, protector.Protect(bookingNumber, Lifetime), Options(context));
    }

    /// <summary>The booking number when the cookie is present and valid; the cookie is removed either way.</summary>
    public static string? Take(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var value))
        {
            return null;
        }

        context.Response.Cookies.Delete(CookieName, Options(context));
        try
        {
            return Protector(context).ToTimeLimitedDataProtector().Unprotect(value);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null; // expired, tampered or from old keys: no message
        }
    }

    private static IDataProtector Protector(HttpContext context) =>
        context.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector(Purpose);

    private static CookieOptions Options(HttpContext context) => new()
    {
        Path = CookiePath,
        MaxAge = Lifetime,
        HttpOnly = true,
        Secure = context.Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        IsEssential = true,
    };
}
