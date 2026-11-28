using Microsoft.AspNetCore.DataProtection;

namespace CarRental.Web.Infrastructure.Bookings;

/// <summary>
/// The one-time "payment received / did not go through" message when the renter comes back from the
/// checkout to /my/bookings (D48: nothing in the URL). Same mechanism as <see cref="SentBookingNotice"/>:
/// a short-lived, protected, HttpOnly cookie that the page reads and deletes on its server render.
/// </summary>
public static class PaymentResultNotice
{
    public const string CookieName = "CarRental.PaymentResult";

    private const string Purpose = "CarRental.PaymentResultNotice";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    public static void Set(HttpContext context, string bookingNumber, bool succeeded)
    {
        var protector = Protector(context).ToTimeLimitedDataProtector();
        context.Response.Cookies.Append(CookieName, protector.Protect($"{(succeeded ? 1 : 0)}|{bookingNumber}", Lifetime), Options(context));
    }

    /// <summary>"1|BK-…" (paid) or "0|BK-…" (failed) when the cookie is present and valid; removed either way.</summary>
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
            return null;
        }
    }

    private static IDataProtector Protector(HttpContext context) =>
        context.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector(Purpose);

    private static CookieOptions Options(HttpContext context) => new()
    {
        Path = SentBookingNotice.CookiePath,
        MaxAge = Lifetime,
        HttpOnly = true,
        Secure = context.Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        IsEssential = true,
    };
}
