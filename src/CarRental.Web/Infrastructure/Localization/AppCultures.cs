using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.Extensions.WebEncoders;
using CarRental.Core.Common;
using CarRental.Core.Common.Validation;
using CarRental.Core.Settings;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Localization;

namespace CarRental.Web.Infrastructure.Localization;

/// <summary>
/// Supported cultures (D21). Arabic is the default. "ar-EG" is used instead of neutral "ar" so dates
/// use the Gregorian calendar (neutral "ar" defaults to Umm al-Qura); resx files are ".ar"/".en" and
/// are found through the parent culture. Requests use the shared <see cref="DisplayCultures"/> instances (Western digits
/// and punctuation in both languages, D21).
/// </summary>
public static class AppCultures
{
    public const string Arabic = DisplayCultures.ArabicName;
    public const string English = DisplayCultures.EnglishName;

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
            // The customized instances, not culture names: the middleware hands these exact objects to the request
            // (and to the Blazor circuit), so every page formats with Western digits and punctuation (D21).
            CultureInfo[] cultures = [DisplayCultures.Arabic, DisplayCultures.English];
            options.DefaultRequestCulture = new RequestCulture(DisplayCultures.Arabic, DisplayCultures.Arabic);
            options.SupportedCultures = cultures;
            options.SupportedUICultures = cultures;

            // D21: the cookie when the switcher is visible, otherwise (and without a cookie) DefaultLanguage.
            // Never Accept-Language.
            options.RequestCultureProviders = [new CustomRequestCultureProvider(ResolveCultureAsync)];
        });

        return services;
    }

    public static string CultureFor(string language) => language == "en" ? English : Arabic;

    private static Task<ProviderCultureResult?> ResolveCultureAsync(HttpContext context)
    {
        var settings = context.RequestServices.GetRequiredService<IRuntimeSettings>();

        if (settings.LanguageSwitcherVisible)
        {
            var cookie = context.Request.Cookies[CookieRequestCultureProvider.DefaultCookieName];
            var fromCookie = cookie is null ? null : CookieRequestCultureProvider.ParseCookieValue(cookie);
            var culture = fromCookie?.UICultures.FirstOrDefault().Value;
            if (IsSupported(culture))
            {
                return Task.FromResult<ProviderCultureResult?>(new ProviderCultureResult(culture!));
            }
        }

        return Task.FromResult<ProviderCultureResult?>(new ProviderCultureResult(CultureFor(settings.DefaultLanguage)));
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
        app.MapGet("/culture/set", (string culture, string? redirectUri, HttpContext context, IRuntimeSettings settings) =>
        {
            if (!IsSupported(culture))
            {
                return Results.BadRequest();
            }

            // Arabic-only (or English-only) clients: switching is off, the cookie would be ignored anyway.
            if (!settings.LanguageSwitcherVisible)
            {
                return Results.LocalRedirect(ToLocalPath(redirectUri));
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
