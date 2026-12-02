using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Demo;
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
    private readonly IClock _clock;

    public NotificationOutbox(IAccountLinkBuilder links, IClock clock)
    {
        _links = links;
        _clock = clock;
    }

    /// <summary>
    /// Renders <paramref name="templateKey"/> in <paramref name="language"/> and adds a pending email row.
    /// Inside the demo seed (<see cref="DemoSeedScope"/>, D53), or to a seeded example.com address on a demo database,
    /// the row is stored as sent and marked, and never goes out.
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

        if (DemoSeedScope.IsActive || await IsSeededDemoAddressAsync(db, recipient))
        {
            notification.Status = NotificationStatus.Sent;
            notification.SentAt = _clock.UtcNow;
            notification.IsDemoSeed = true;
        }

        db.Notifications.Add(notification);
        return notification;
    }

    /// <summary>
    /// On a demo database (D53), the seeded accounts and customers use the reserved example.com domain: their emails
    /// never go out, whenever they are written (later reminders, staff actions on seeded bookings). Visitors' own
    /// addresses are sent as usual.
    /// </summary>
    private static async Task<bool> IsSeededDemoAddressAsync(AppDbContext db, string recipient) =>
        recipient.EndsWith("@" + DemoCatalog.EmailDomain, StringComparison.OrdinalIgnoreCase)
        && await DemoSeeder.IsDemoDatabaseAsync(db);

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
