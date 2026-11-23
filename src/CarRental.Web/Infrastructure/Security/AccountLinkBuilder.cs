using System.Globalization;
using CarRental.Core.Users;

namespace CarRental.Web.Infrastructure.Security;

/// <summary>
/// Builds absolute account links. Uses <c>App:PublicBaseUrl</c> when set (recommended behind a proxy),
/// otherwise the scheme and host of the current request.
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

    private string BaseUrl()
    {
        var configured = _configuration["App:PublicBaseUrl"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.EndsWith('/') ? configured : configured + "/";
        }

        var request = _httpContextAccessor.HttpContext?.Request
            ?? throw new InvalidOperationException("App:PublicBaseUrl is not set and there is no current request to build account links from.");

        return $"{request.Scheme}://{request.Host}{request.PathBase}/";
    }
}
