using System.Net;
using Microsoft.AspNetCore.Components;

namespace CarRental.Web.Components.Shared;

/// <summary>
/// Dates, times and numbers inside running text (UI guidelines §1.4): each is a direction-isolated left-to-right
/// run (<c>&lt;bdi dir="ltr"&gt;</c>), so an Arabic sentence never reorders "18/12/2026 10:00 ص" or splits it
/// around a link. In markup on its own, write <c>&lt;bdi dir="ltr"&gt;</c> directly.
/// </summary>
public static class Bidi
{
    /// <summary>A localized sentence (a format string) with its arguments isolated. Everything is HTML-encoded.</summary>
    public static MarkupString Format(string format, params string[] values) =>
        new(string.Format(System.Globalization.CultureInfo.CurrentCulture, WebUtility.HtmlEncode(format),
            values.Select(v => (object)Isolate(v)).ToArray()));

    /// <summary>One value as an isolated left-to-right run.</summary>
    public static MarkupString Ltr(string value) => new(Isolate(value));

    /// <summary>
    /// Plain text that cannot hold markup (an option, SVG text): the value between the Unicode isolates LRI and PDI,
    /// so "-5,000" keeps its minus in front in Arabic too.
    /// </summary>
    public static string LtrText(string value) => $"\u2066{value}\u2069";

    /// <summary>
    /// Plain text in its own natural direction (the FSI and PDI isolates): a name or a plate that may be Arabic or
    /// Latin, so it never reorders the sentence around it.
    /// </summary>
    public static string AutoText(string value) => $"\u2068{value}\u2069";

    /// <summary>A plate in plain text: one left-to-right isolated run with no-break spaces, so it never wraps.</summary>
    public static string PlateText(string? value) => LtrText((value ?? string.Empty).Replace(' ', '\u00A0'));

    private static string Isolate(string value) => $"<bdi dir=\"ltr\">{WebUtility.HtmlEncode(value)}</bdi>";
}
