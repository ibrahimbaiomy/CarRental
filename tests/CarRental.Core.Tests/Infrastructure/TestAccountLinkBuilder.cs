using CarRental.Core.Users;

namespace CarRental.Core.Tests.Infrastructure;

public sealed class TestAccountLinkBuilder : IAccountLinkBuilder
{
    public const string BaseUrl = "https://carrental.test/";

    public string EmailConfirmation(int userId, string encodedCode) =>
        $"{BaseUrl}Account/ConfirmEmail?userId={userId}&code={encodedCode}";

    public string PasswordReset(string encodedCode) =>
        $"{BaseUrl}Account/ResetPassword?code={encodedCode}";

    public string? PublicFileUrl(string publicPath) => $"{BaseUrl}media/{publicPath}";

    public string? PageUrl(string relativePath) => $"{BaseUrl}{relativePath.TrimStart('/')}";

    /// <summary>Extracts the "code" query value from a link found in an email body.</summary>
    public static string ExtractCode(string body)
    {
        var start = body.IndexOf("code=", StringComparison.Ordinal) + "code=".Length;
        var end = body.IndexOf('"', start);
        return body[start..end];
    }
}
