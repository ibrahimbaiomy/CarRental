using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.Extensions.WebEncoders;
using CarRental.Core.Common.Validation;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Localization;

namespace CarRental.Web.Infrastructure.Localization;

/// <summary>
/// Supported cultures (D21). Arabic is the default. "ar-EG" is used instead of neutral "ar" so dates
/// use the Gregorian calendar (neutral "ar" defaults to Umm al-Qura); resx files are ".ar"/".en" and
/// are found through the parent culture.
/// </summary>
public static class AppCultures
{
    public const string Arabic = "ar-EG";
    public const string English = "en-US";

    public static readonly string[] Supported = [Arabic, English];

    public static bool IsSupported(string? culture) =>
        culture is not null && Supported.Contains(culture, StringComparer.OrdinalIgnoreCase);

    public static bool IsRightToLeft => CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;

    /// <summary>"ar" or "en", as stored in Customer.PreferredLanguage.</summary>
    public static string CurrentLanguage => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    public static IServiceCollection AddAppLocalization(this IServiceCollection services)
    {
        services.AddLocalization(options => options.ResourcesPath = "Resources");

        // Emit Arabic text as-is instead of HTML entities (smaller pages on mobile networks).
        services.Configure<WebEncoderOptions>(options =>
            options.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));
        services.Configure<RequestLocalizationOptions>(options =>
        {
            options.SetDefaultCulture(Arabic)
                .AddSupportedCultures(Supported)
                .AddSupportedUICultures(Supported);

            // Cookie only: Arabic stays the default unless the user picks English (no Accept-Language).
            options.RequestCultureProviders = [new CookieRequestCultureProvider()];
        });

        return services;
    }

    public static WebApplication UseAppLocalization(this WebApplication app)
    {
        app.UseRequestLocalization();

        var localizer = app.Services.GetRequiredService<IStringLocalizer<SharedResource>>();
        ValidationMessages.UseLocalizer(key =>
        {
            var text = localizer[key];
            return text.ResourceNotFound ? null : text.Value;
        });

        // Language switch: remembers the choice in the culture cookie, then goes back to a local page.
        app.MapGet("/culture/set", (string culture, string? redirectUri, HttpContext context) =>
        {
            if (!IsSupported(culture))
            {
                return Results.BadRequest();
            }

            context.Response.Cookies.Append(
                CookieRequestCultureProvider.DefaultCookieName,
                CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
                new CookieOptions
                {
                    Expires = DateTimeOffset.UtcNow.AddYears(1),
                    IsEssential = true,
                    HttpOnly = true,
                    Secure = true,
                    SameSite = SameSiteMode.Lax,
                });

            return Results.LocalRedirect(ToLocalPath(redirectUri));
        });

        return app;
    }

    private static string ToLocalPath(string? redirectUri)
    {
        var path = "/" + (redirectUri ?? string.Empty).TrimStart('/', '\\');
        var isLocal = !path.StartsWith("//", StringComparison.Ordinal)
            && !path.StartsWith("/\\", StringComparison.Ordinal)
            && !path.Contains("://", StringComparison.Ordinal);
        return isLocal ? path : "/";
    }
}
