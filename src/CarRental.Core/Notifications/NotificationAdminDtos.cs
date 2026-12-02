using CarRental.Core.Common.Validation;

namespace CarRental.Core.Notifications;

/// <summary>Filter for the Admin outbox list. Days are company-local (D52).</summary>
public sealed class NotificationFilterDto
{
    /// <summary>Recipient or subject.</summary>
    [TextLength(100)]
    public string? Search { get; set; }

    public NotificationStatus? Status { get; set; }

    public string? TemplateKey { get; set; }

    public DateOnly? CreatedFrom { get; set; }

    public DateOnly? CreatedTo { get; set; }

    public Common.PageRequest Page { get; set; } = new();
}

/// <summary>One outbox row for the Admin list. The body is never included: it may carry account links (D33).</summary>
public sealed record NotificationListDto(
    long Id,
    DateTimeOffset CreatedAt,
    NotificationChannel Channel,
    string TemplateKey,
    string Language,
    string Recipient,
    string Subject,
    NotificationStatus Status,
    int Attempts,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? SentAt,
    string? Error,
    bool IsDemoSeed,
    byte[] RowVersion);

/// <summary>Counts shown above the list.</summary>
public sealed record NotificationCountsDto(int Pending, int Failed);
