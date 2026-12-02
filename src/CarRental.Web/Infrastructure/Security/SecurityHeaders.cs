namespace CarRental.Web.Infrastructure.Security;

/// <summary>
/// Response headers on every response (D18), set by the app itself so a deployment without Caddy has them too:
/// no MIME sniffing, no framing by other sites (the app's own frames, the invoice print frame and the template
/// preview, are same-origin), and no full URLs (query strings) sent to other sites. HSTS comes from <c>UseHsts</c>
/// outside Development.
/// </summary>
public static class SecurityHeaders
{
    public const string FrameAncestors = "frame-ancestors 'self'";

    public static readonly TimeSpan HstsMaxAge = TimeSpan.FromDays(365);

    public static IServiceCollection AddAppHsts(this IServiceCollection services) =>
        services.AddHsts(options => options.MaxAge = HstsMaxAge); // no includeSubDomains/preload: the domain may be shared

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            // At send time, so error pages and re-executed status pages get them as well.
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.TryAdd("X-Content-Type-Options", "nosniff");
                headers.TryAdd("X-Frame-Options", "SAMEORIGIN"); // older browsers without CSP frame-ancestors
                headers.TryAdd("Content-Security-Policy", FrameAncestors);
                headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
                return Task.CompletedTask;
            });
            return next(context);
        });
}
