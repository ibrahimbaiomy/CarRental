using System.Net;
using System.Text.RegularExpressions;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Notifications;

/// <summary>
/// Writes outbox rows (D33). Callers pass their own <see cref="AppDbContext"/> and save it themselves,
/// so the row commits in the same transaction as the business change (D46a).
/// </summary>
public partial class NotificationOutbox
{
    /// <summary>
    /// Renders <paramref name="templateKey"/> in <paramref name="language"/> and adds a pending email row.
    /// Values are HTML-encoded in the body. Does not call SaveChanges.
    /// </summary>
    public async Task<Notification> EnqueueEmailAsync(
        AppDbContext db,
        string templateKey,
        string language,
        string recipient,
        IReadOnlyDictionary<string, string> values,
        string? relatedEntityType = null,
        long? relatedEntityId = null)
    {
        var lang = Languages.OrDefault(language);
        var template = await db.NotificationTemplates.AsNoTracking()
            .SingleOrDefaultAsync(t => t.Key == templateKey && t.Language == lang)
            ?? throw new InvalidOperationException($"Notification template '{templateKey}' ({lang}) is missing. Check the seed.");

        var notification = new Notification
        {
            Channel = NotificationChannel.Email,
            Recipient = recipient,
            Subject = Render(template.Subject, values, htmlEncode: false),
            Body = Render(template.Body, values, htmlEncode: true),
            TemplateKey = templateKey,
            Language = lang,
            Status = NotificationStatus.Pending,
            RelatedEntityType = relatedEntityType,
            RelatedEntityId = relatedEntityId,
        };

        db.Notifications.Add(notification);
        return notification;
    }

    internal static string Render(string text, IReadOnlyDictionary<string, string> values, bool htmlEncode)
    {
        return PlaceholderRegex().Replace(text, match =>
        {
            if (!values.TryGetValue(match.Groups[1].Value, out var value))
            {
                return match.Value;
            }

            return htmlEncode ? WebUtility.HtmlEncode(value) : value;
        });
    }

    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_]+)\s*\}\}")]
    private static partial Regex PlaceholderRegex();
}
