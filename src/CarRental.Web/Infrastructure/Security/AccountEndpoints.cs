using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace CarRental.Web.Infrastructure.Security;

public static class AccountEndpoints
{
    /// <summary>Sign-out is a form POST (antiforgery is validated for [FromForm] minimal API endpoints).</summary>
    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/Account/Logout", async (
            [FromServices] SignInManager<ApplicationUser> signInManager,
            [FromForm] string? returnUrl) =>
        {
            await signInManager.SignOutAsync();
            var target = LocalUrl.OrEmpty(returnUrl);
            return TypedResults.LocalRedirect(target.StartsWith('/') ? target : "~/" + target);
        });

        return endpoints;
    }
}

/// <summary>
/// Return-URL guard against open redirects: accepts base-relative ("admin") and path-absolute ("/admin",
/// as sent by the cookie handler) URLs; rejects absolute, protocol-relative ("//x") and "/\" URLs.
/// </summary>
public static class LocalUrl
{
    public static string OrEmpty(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        var trimmed = url.Trim();
        var isLocal = Uri.IsWellFormedUriString(trimmed, UriKind.Relative)
            && !trimmed.StartsWith("//", StringComparison.Ordinal)
            && !trimmed.StartsWith("/\\", StringComparison.Ordinal)
            && !trimmed.StartsWith('\\')
            && !trimmed.Contains("://", StringComparison.Ordinal);
        return isLocal ? trimmed : string.Empty;
    }
}
