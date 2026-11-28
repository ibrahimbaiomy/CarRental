namespace CarRental.Core.Users;

/// <summary>
/// Absolute links put into emails. Implemented by the web host. Identity confirmation and
/// reset links carry userId plus a token: the documented exception of D48.
/// </summary>
public interface IAccountLinkBuilder
{
    string EmailConfirmation(int userId, string encodedCode);

    string PasswordReset(string encodedCode);

    /// <summary>
    /// Absolute URL of a public file (D17), such as the company logo in the email layout; null when no base
    /// URL is known (no <c>App:PublicBaseUrl</c> and no current request, e.g. the background worker).
    /// </summary>
    string? PublicFileUrl(string publicPath);

    /// <summary>
    /// Absolute URL of a page of the site (a relative path without ids, D48), such as the staff incidents list
    /// in an operations email; null when no base URL is known.
    /// </summary>
    string? PageUrl(string relativePath);
}
