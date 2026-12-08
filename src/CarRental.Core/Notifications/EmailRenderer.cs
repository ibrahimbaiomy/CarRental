using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Notifications;

/// <summary>Company details shown in the fixed email layout (D57), in one language.</summary>
public sealed record EmailBrandingDto(string CompanyName, string? LogoUrl, string? Phone, string? Email, string? Address)
{
    /// <summary>Reads the company settings (D22). The logo needs an absolute URL; without one it is left out.</summary>
    public static async Task<EmailBrandingDto> LoadAsync(AppDbContext db, IAccountLinkBuilder links, string language)
    {
        var company = await db.RentalSettings.AsNoTracking()
            .Select(s => new { s.CompanyNameAr, s.CompanyNameEn, s.CompanyPhone, s.CompanyEmail, s.CompanyAddress, s.LogoPath })
            .SingleAsync();

        var name = language == Languages.English
            ? FirstFilled(company.CompanyNameEn, company.CompanyNameAr)
            : FirstFilled(company.CompanyNameAr, company.CompanyNameEn);
        var logo = string.IsNullOrWhiteSpace(company.LogoPath) ? null : links.PublicFileUrl(company.LogoPath);

        return new EmailBrandingDto(name, logo, company.CompanyPhone, company.CompanyEmail, company.CompanyAddress);
    }

    private static string FirstFilled(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) ? first.Trim() : second?.Trim() ?? string.Empty;
}

/// <summary>
/// Turns a plain-text template into an email (D57). Admins never write HTML: the template text and every
/// placeholder value are HTML-encoded, each non-empty line becomes a paragraph, and <c>{{Link}}</c> becomes a
/// button (only for an absolute http/https URL; anything else stays text). The result is wrapped in one fixed
/// branded layout (logo, company name, footer) with the direction of the language.
/// </summary>
public static partial class EmailRenderer
{
    public const string LinkPlaceholder = "Link";

    /// <summary>Placeholder names used in <paramref name="text"/>, in order of first use.</summary>
    public static IReadOnlyList<string> PlaceholdersIn(string text) =>
        PlaceholderRegex().Matches(text ?? string.Empty).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>
    /// Subject line: plain text (a mail header, not HTML), so nothing is encoded; line breaks in values become spaces.
    /// Unknown placeholders stay as written.
    /// </summary>
    public static string RenderSubject(string subject, IReadOnlyDictionary<string, string> values)
    {
        var text = PlaceholderRegex().Replace(subject ?? string.Empty, match =>
            values.TryGetValue(match.Groups[1].Value, out var value) ? value : match.Value);
        return NewLineRegex().Replace(text, " ").Trim();
    }

    /// <summary>The whole email document (fixed layout + body).</summary>
    public static string RenderEmail(string body, IReadOnlyDictionary<string, string> values, EmailBrandingDto branding,
        string language, string linkLabel)
    {
        ArgumentNullException.ThrowIfNull(branding);
        var rtl = language != Languages.English;
        var dir = rtl ? "rtl" : "ltr";
        var align = rtl ? "right" : "left";
        var font = rtl ? "Tahoma,Arial,sans-serif" : "Arial,Helvetica,sans-serif";
        var html = new StringBuilder();

        html.Append("<!DOCTYPE html><html lang=\"").Append(rtl ? "ar" : "en").Append("\" dir=\"").Append(dir).Append("\">")
            .Append("<head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"></head>")
            .Append("<body style=\"margin:0;padding:0;background:#f3f4f6;\">")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:#f3f4f6;\"><tr><td align=\"center\" style=\"padding:24px 12px;\">")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" dir=\"").Append(dir)
            .Append("\" style=\"max-width:600px;background:#ffffff;border-radius:8px;font-family:").Append(font)
            .Append(";color:#1f2937;font-size:15px;line-height:1.6;text-align:").Append(align).Append(";\">");

        // Header: logo and company name.
        html.Append("<tr><td style=\"padding:20px 24px;border-bottom:3px solid #0d6efd;\">");
        if (IsHttpUrl(branding.LogoUrl))
        {
            html.Append("<img src=\"").Append(Attr(branding.LogoUrl!)).Append("\" alt=\"").Append(Attr(branding.CompanyName))
                .Append("\" style=\"max-height:48px;max-width:180px;display:block;margin-bottom:8px;\">");
        }

        if (!string.IsNullOrWhiteSpace(branding.CompanyName))
        {
            html.Append("<div style=\"font-size:18px;font-weight:bold;\">").Append(Text(branding.CompanyName)).Append("</div>");
        }

        html.Append("</td></tr>");

        // Content.
        html.Append("<tr><td style=\"padding:24px;\">").Append(RenderBody(body, values, linkLabel)).Append("</td></tr>");

        // Footer: contact details.
        var contact = new[] { branding.Phone, branding.Email, branding.Address }
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => Text(v!.Trim()))
            .ToList();
        html.Append("<tr><td style=\"padding:16px 24px;border-top:1px solid #e5e7eb;color:#6b7280;font-size:12px;\">");
        if (!string.IsNullOrWhiteSpace(branding.CompanyName))
        {
            html.Append("<div>").Append(Text(branding.CompanyName)).Append("</div>");
        }

        if (contact.Count > 0)
        {
            html.Append("<div>").Append(string.Join(" · ", contact)).Append("</div>");
        }

        html.Append("</td></tr></table></td></tr></table></body></html>");
        return html.ToString();
    }

    /// <summary>
    /// The body part only: one paragraph per non-empty line, everything encoded, {{Link}} as a button. A line that
    /// is empty once its placeholders are filled (an unchosen delivery, D66) is left out.
    /// </summary>
    public static string RenderBody(string body, IReadOnlyDictionary<string, string> values, string linkLabel)
    {
        ArgumentNullException.ThrowIfNull(values);
        var html = new StringBuilder();
        foreach (var rawLine in NewLineRegex().Split(body ?? string.Empty))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var paragraph = new StringBuilder();
            var position = 0;
            foreach (Match match in PlaceholderRegex().Matches(line))
            {
                paragraph.Append(Text(line[position..match.Index]));
                paragraph.Append(RenderValue(match, values, linkLabel));
                position = match.Index + match.Length;
            }

            paragraph.Append(Text(line[position..]));
            if (string.IsNullOrWhiteSpace(paragraph.ToString()))
            {
                continue;
            }

            html.Append("<p style=\"margin:0 0 14px 0;\">").Append(paragraph).Append("</p>");
        }

        return html.ToString();
    }

    private static string RenderValue(Match match, IReadOnlyDictionary<string, string> values, string linkLabel)
    {
        var name = match.Groups[1].Value;
        if (!values.TryGetValue(name, out var value))
        {
            return Text(match.Value);
        }

        if (name == LinkPlaceholder && IsHttpUrl(value))
        {
            return "<a href=\"" + Attr(value) + "\" style=\"display:inline-block;padding:10px 22px;background:#0d6efd;color:#ffffff;"
                + "text-decoration:none;border-radius:6px;font-weight:bold;\">" + Text(linkLabel) + "</a>";
        }

        // A value may hold several lines (notes, reasons): keep them, encoded.
        return string.Join("<br>", NewLineRegex().Split(value).Select(Text));
    }

    private static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    private static string Text(string value) => WebUtility.HtmlEncode(value);

    private static string Attr(string value) => WebUtility.HtmlEncode(value);

    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_]+)\s*\}\}")]
    private static partial Regex PlaceholderRegex();

    [GeneratedRegex(@"\r\n|\r|\n")]
    private static partial Regex NewLineRegex();
}
