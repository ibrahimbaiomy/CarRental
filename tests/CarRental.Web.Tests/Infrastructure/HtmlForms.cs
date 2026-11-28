using System.Net;
using System.Text.RegularExpressions;

namespace CarRental.Web.Tests.Infrastructure;

/// <summary>Reads forms out of server-rendered HTML, the way a browser would post them.</summary>
public static partial class HtmlForms
{
    /// <summary>All forms in the page, as raw HTML.</summary>
    public static IReadOnlyList<string> Forms(string html) => FormRegex().Matches(html).Select(m => m.Value).ToList();

    /// <summary>The single form whose HTML contains <paramref name="marker"/>.</summary>
    public static string Form(string html, string marker) => Assert.Single(Forms(html), f => f.Contains(marker, StringComparison.Ordinal));

    /// <summary>The hidden inputs of a form (antiforgery token, handler, carried values).</summary>
    public static Dictionary<string, string> HiddenFields(string form) =>
        InputRegex().Matches(form)
            .Select(m => m.Value)
            .Where(tag => Attribute(tag, "type") == "hidden" && Attribute(tag, "name") is not null)
            .ToDictionary(tag => Attribute(tag, "name")!, tag => Attribute(tag, "value") ?? string.Empty);

    /// <summary>The value attribute of the input named <paramref name="name"/>, or null when it has none.</summary>
    public static string? InputValue(string html, string name)
    {
        var tag = Assert.Single(InputRegex().Matches(html).Select(m => m.Value), t => Attribute(t, "name") == name);
        return Attribute(tag, "value");
    }

    /// <summary>True when the checkbox with this name and value (case-insensitive) is rendered checked.</summary>
    public static bool IsChecked(string html, string name, string value)
    {
        var tag = Assert.Single(InputRegex().Matches(html).Select(m => m.Value),
            t => Attribute(t, "name") == name && string.Equals(Attribute(t, "value"), value, StringComparison.OrdinalIgnoreCase));
        return Regex.IsMatch(tag, @"\schecked(\s|=|/|>)");
    }

    public static async Task<HttpResponseMessage> PostAsync(HttpClient client, string url, IDictionary<string, string> fields) =>
        await client.PostAsync(url, new FormUrlEncodedContent(fields));

    /// <summary>Signs in through the real login form; the client keeps the cookie.</summary>
    public static async Task SignInAsync(HttpClient client, string email, string password)
    {
        var page = await client.GetStringAsync("Account/Login");
        var fields = HiddenFields(Form(page, "Input.Email"));
        fields["Input.Email"] = email;
        fields["Input.Password"] = password;
        var response = await PostAsync(client, "Account/Login", fields);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    private static string? Attribute(string tag, string name)
    {
        var match = Regex.Match(tag, $@"\s{Regex.Escape(name)}=""([^""]*)""");
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value) : null;
    }

    [GeneratedRegex(@"<form\b[^>]*>.*?</form>", RegexOptions.Singleline)]
    private static partial Regex FormRegex();

    [GeneratedRegex(@"<input\b[^>]*>", RegexOptions.Singleline)]
    private static partial Regex InputRegex();
}
