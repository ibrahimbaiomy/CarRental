using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Notifications;

/// <summary>
/// Writes outbox rows (D33). Callers pass their own <see cref="AppDbContext"/> and save it themselves,
/// so the row commits in the same transaction as the business change (D46a). The email is rendered here,
/// once: the plain-text template inside the fixed branded layout, every value HTML-encoded (D57).
/// </summary>
public class NotificationOutbox
{
    private readonly IAccountLinkBuilder _links;

    public NotificationOutbox(IAccountLinkBuilder links)
    {
        _links = links;
    }

    /// <summary>
    /// Renders <paramref name="templateKey"/> in <paramref name="language"/> and adds a pending email row.
    /// Does not call SaveChanges.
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

        var branding = await EmailBrandingDto.LoadAsync(db, _links, lang);
        var linkLabel = NotificationTemplateCatalog.Find(templateKey)?.LinkLabel(lang) ?? string.Empty;

        var notification = new Notification
        {
            Channel = NotificationChannel.Email,
            Recipient = recipient,
            Subject = Truncate(EmailRenderer.RenderSubject(template.Subject, values), 300),
            Body = EmailRenderer.RenderEmail(template.Body, values, branding, lang, linkLabel),
            TemplateKey = templateKey,
            Language = lang,
            Status = NotificationStatus.Pending,
            RelatedEntityType = relatedEntityType,
            RelatedEntityId = relatedEntityId,
        };

        db.Notifications.Add(notification);
        return notification;
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
