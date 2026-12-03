using System.Globalization;
using CarRental.Core.Users;
using CarRental.Web.Infrastructure.Storage;

namespace CarRental.Web.Infrastructure.Security;

/// <summary>
/// Builds absolute email links. Uses <c>App:PublicBaseUrl</c> when set (required outside Development, D18),
/// otherwise the scheme and host of the current request. In Development with neither (the demo seed and the worker run
/// without a request) it falls back to the app's own https address: the https entry of <c>urls</c>
/// (<c>ASPNETCORE_URLS</c>, set by the launch profile), else the https port, else <c>https://localhost/</c>.
/// </summary>
public sealed class AccountLinkBuilder : IAccountLinkBuilder
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;

    public AccountLinkBuilder(IHttpContextAccessor httpContextAccessor, IConfiguration configuration, IHostEnvironment environment)
    {
        _httpContextAccessor = httpContextAccessor;
        _configuration = configuration;
        _environment = environment;
    }

    public string EmailConfirmation(int userId, string encodedCode) =>
        $"{BaseUrl()}Account/ConfirmEmail?userId={userId.ToString(CultureInfo.InvariantCulture)}&code={Uri.EscapeDataString(encodedCode)}";

    public string PasswordReset(string encodedCode) =>
        $"{BaseUrl()}Account/ResetPassword?code={Uri.EscapeDataString(encodedCode)}";

    public string? PublicFileUrl(string publicPath)
    {
        var baseUrl = TryBaseUrl();
        return baseUrl is null || string.IsNullOrWhiteSpace(publicPath)
            ? null
            : $"{baseUrl}{StorageSetup.PublicRequestPath.Trim('/')}/{publicPath.TrimStart('/')}";
    }

    public string? PageUrl(string relativePath)
    {
        var baseUrl = TryBaseUrl();
        return baseUrl is null ? null : $"{baseUrl}{relativePath.TrimStart('/')}";
    }

    private string BaseUrl() => TryBaseUrl()
        ?? throw new InvalidOperationException("App:PublicBaseUrl is not set and there is no current request to build account links from (required outside Development, D18).");

    private string? TryBaseUrl()
    {
        var configured = _configuration["App:PublicBaseUrl"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.EndsWith('/') ? configured : configured + "/";
        }

        var request = _httpContextAccessor.HttpContext?.Request;
        if (request is not null)
        {
            return $"{request.Scheme}://{request.Host}{request.PathBase}/";
        }

        return _environment.IsDevelopment() ? DevelopmentAddress(_configuration) : null;
    }

    /// <summary>The app's own https address in Development, for links written without a request.</summary>
    internal static string DevelopmentAddress(IConfiguration configuration)
    {
        var https = (configuration["urls"] ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(u => u.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        if (https is not null && Uri.TryCreate(LocalHost(https), UriKind.Absolute, out var uri))
        {
            return $"https://{uri.Authority}/";
        }

        var port = (configuration["https_ports"] ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p != 443
            ? $"https://localhost:{p.ToString(CultureInfo.InvariantCulture)}/"
            : "https://localhost/";
    }

    /// <summary>Wildcard listen hosts ("*", "+", 0.0.0.0, [::]) become localhost.</summary>
    private static string LocalHost(string url)
    {
        foreach (var wildcard in new[] { "://*", "://+", "://0.0.0.0", "://[::]" })
        {
            if (url.Contains(wildcard, StringComparison.Ordinal))
            {
                return url.Replace(wildcard, "://localhost", StringComparison.Ordinal);
            }
        }

        return url;
    }
}
