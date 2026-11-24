using System.Text;
using System.Text.RegularExpressions;

namespace CarRental.Core.Common;

/// <summary>URL-safe identifiers used in query strings instead of entity ids (D48).</summary>
public static partial class Slugs
{
    public const int MaxLength = 100;

    /// <summary>Lowercase a-z and digits, single hyphens between words: "economy", "suv-4x4".</summary>
    public static bool IsValid(string? slug) =>
        !string.IsNullOrEmpty(slug) && slug.Length <= MaxLength && SlugRegex().IsMatch(slug);

    /// <summary>
    /// Builds a slug from a name: lowercase, every run of other characters becomes one hyphen.
    /// Returns <paramref name="fallback"/> when nothing usable remains (e.g. no Latin letters or digits).
    /// </summary>
    public static string FromName(string? name, string fallback)
    {
        var builder = new StringBuilder();
        var pendingHyphen = false;
        foreach (var c in (name ?? string.Empty).ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                if (pendingHyphen && builder.Length > 0)
                {
                    builder.Append('-');
                }

                builder.Append(c);
                pendingHyphen = false;
            }
            else
            {
                pendingHyphen = true;
            }
        }

        var slug = builder.ToString();
        if (slug.Length > MaxLength - 4)
        {
            slug = slug[..(MaxLength - 4)].TrimEnd('-');
        }

        return slug.Length == 0 ? fallback : slug;
    }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex SlugRegex();
}
