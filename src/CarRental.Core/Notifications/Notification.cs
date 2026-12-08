using CarRental.Core.Common;

namespace CarRental.Core.Notifications;

public enum NotificationChannel
{
    Email,
    Sms,
    WhatsApp,
}

public enum NotificationStatus
{
    Pending,
    Sent,
    Failed,
}

/// <summary>
/// Outbox row (D33). Written in the same transaction as the business change, already rendered in the
/// recipient's language; the dispatcher sends it with retry. <see cref="Body"/> may contain confirmation
/// or reset links and is never logged.
/// </summary>
public class Notification : BaseEntity<long>
{
    public NotificationChannel Channel { get; set; }

    public string Recipient { get; set; } = string.Empty;

    private string _subject = string.Empty;

    public string Subject
    {
        get => _subject;
        set
        {
            _subject = value;
            SearchSubject = CarRental.Core.Common.ArabicSearch.Normalize(value);
        }
    }

    /// <summary>Search key of <see cref="Subject"/> (D68, <see cref="CarRental.Core.Common.ArabicSearch"/>), kept in step by the setter.</summary>
    public string SearchSubject { get; private set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public string TemplateKey { get; set; } = string.Empty;

    /// <summary>"ar" or "en", chosen when the row is written.</summary>
    public string Language { get; set; } = string.Empty;

    public NotificationStatus Status { get; set; } = NotificationStatus.Pending;

    public int Attempts { get; set; }

    /// <summary>Earliest time of the next attempt (retry backoff); null = as soon as possible.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    /// <summary>Last failure (exception type and message only).</summary>
    public string? Error { get; set; }

    public string? RelatedEntityType { get; set; }

    public long? RelatedEntityId { get; set; }

    /// <summary>
    /// Written by the demo seed (D53): stored as <see cref="NotificationStatus.Sent"/> without going out, so the
    /// nightly reset uses no mail quota. Shown as "Demo seed, not sent" on the Admin screen.
    /// </summary>
    public bool IsDemoSeed { get; set; }
}

/// <summary>Editable message template per key and language (D21, D33). Placeholders: <c>{{Name}}</c>.</summary>
public class NotificationTemplate : BaseEntity<int>
{
    public string Key { get; set; } = string.Empty;

    public string Language { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;
}
