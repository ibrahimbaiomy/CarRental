namespace CarRental.Web.Infrastructure.Security;

/// <summary>
/// <c>App:PublicBaseUrl</c> (D18, D57): the public address of the site, used for every absolute link and the logo in
/// emails, also those written by the background worker, which has no request to take the host from. Required outside
/// Development, as an absolute https URL; startup stops with the reason otherwise.
/// </summary>
public static class PublicBaseUrlSetup
{
    public const string ConfigKey = "App:PublicBaseUrl";

    /// <summary>Why the value cannot be used, or null when it is fine (or not needed in Development).</summary>
    public static string? Refusal(string? value, bool development)
    {
        if (development && string.IsNullOrWhiteSpace(value))
        {
            return null; // links come from the current request; worker emails have no logo
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            return $"{ConfigKey} is required outside Development: set it to the public https address of the site (for example https://cars.example.com/), used for links and the logo in emails.";
        }

        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return $"{ConfigKey} must be an absolute https URL without query or fragment (for example https://cars.example.com/); got '{value}'.";
        }

        return null;
    }

    /// <summary>Stops startup when <see cref="Refusal"/> gives a reason.</summary>
    public static void Validate(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var refusal = Refusal(builder.Configuration[ConfigKey], builder.Environment.IsDevelopment());
        if (refusal is not null)
        {
            throw new InvalidOperationException(refusal);
        }
    }
}
