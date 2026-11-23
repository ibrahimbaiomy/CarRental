using System.Globalization;
using Microsoft.AspNetCore.DataProtection;

namespace CarRental.Web.Infrastructure.Storage;

/// <summary>
/// Short-lived links to private attachments (D17, D48): the URL carries a Data Protection token valid
/// for 10 minutes instead of the attachment id. The controller still checks access in Core.
/// </summary>
public sealed class FileTokenService
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly ITimeLimitedDataProtector _protector;

    public FileTokenService(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector("CarRental.PrivateFiles.v1").ToTimeLimitedDataProtector();
    }

    /// <summary>Base-relative URL of a private attachment, valid for <see cref="Lifetime"/>.</summary>
    public string CreateUrl(long attachmentId) =>
        "files/" + _protector.Protect(attachmentId.ToString(CultureInfo.InvariantCulture), Lifetime);

    /// <returns>The attachment id, or null when the token is invalid or expired.</returns>
    public long? TryRead(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        try
        {
            var value = _protector.Unprotect(token);
            return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }
}
