using System.Threading.RateLimiting;

namespace CarRental.Web.Infrastructure.Security;

/// <summary>
/// Rate limiting for account form posts (login, register, password reset, resend confirmation) (D18).
/// Counts POSTs only, per client IP and page. GET page views are never limited. Behind a reverse proxy,
/// forwarded headers must be configured so the client IP is real (deployment, Session 11).
/// </summary>
public static class RateLimitPolicies
{
    public const string AccountForms = "account-forms";

    /// <summary>Query flag the pages read to show the "too many attempts" message.</summary>
    public const string RejectedQueryFlag = "rateLimited";

    public static IServiceCollection AddAppRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var permitLimit = Math.Max(1, configuration.GetValue("RateLimiting:AccountForms:PermitLimit", 10));
        var window = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("RateLimiting:AccountForms:WindowSeconds", 60)));

        services.AddRateLimiter(options =>
        {
            options.AddPolicy(AccountForms, context =>
            {
                if (!HttpMethods.IsPost(context.Request.Method))
                {
                    return RateLimitPartition.GetNoLimiter("get");
                }

                var key = $"{context.Connection.RemoteIpAddress}|{context.Request.Path}";
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = window,
                    QueueLimit = 0,
                });
            });

            // Back to the same page with a flag, so the user sees a localized message instead of a bare 429.
            options.OnRejected = (context, _) =>
            {
                var request = context.HttpContext.Request;
                context.HttpContext.Response.StatusCode = StatusCodes.Status303SeeOther;
                context.HttpContext.Response.Headers.Location = $"{request.PathBase}{request.Path}?{RejectedQueryFlag}=1";
                return ValueTask.CompletedTask;
            };
        });

        return services;
    }
}
