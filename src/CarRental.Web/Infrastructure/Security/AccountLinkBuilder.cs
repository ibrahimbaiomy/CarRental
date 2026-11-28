using System.Globalization;
using CarRental.Core.Users;
using CarRental.Web.Infrastructure.Storage;

namespace CarRental.Web.Infrastructure.Security;

/// <summary>
/// Builds absolute email links. Uses <c>App:PublicBaseUrl</c> when set (recommended behind a proxy, and needed
/// for the logo in emails written by the background worker), otherwise the scheme and host of the current request.
/// </summary>
public sealed class AccountLinkBuilder : IAccountLinkBuilder
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IConfiguration _configuration;

    public AccountLinkBuilder(IHttpContextAccessor httpContextAccessor, IConfiguration configuration)
    {
        _httpContextAccessor = httpContextAccessor;
        _configuration = configuration;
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
        ?? throw new InvalidOperationException("App:PublicBaseUrl is not set and there is no current request to build account links from.");

    private string? TryBaseUrl()
    {
        var configured = _configuration["App:PublicBaseUrl"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.EndsWith('/') ? configured : configured + "/";
        }

        var request = _httpContextAccessor.HttpContext?.Request;
        return request is null ? null : $"{request.Scheme}://{request.Host}{request.PathBase}/";
    }
}
