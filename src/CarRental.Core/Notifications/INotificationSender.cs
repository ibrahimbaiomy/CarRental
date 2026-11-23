namespace CarRental.Core.Notifications;

/// <summary>
/// Sends one message on one channel (D6). Implemented in CarRental.Web/Infrastructure (SMTP email now;
/// SMS/WhatsApp when a provider is chosen). Throws on failure; the dispatcher records it and retries.
/// </summary>
public interface INotificationSender
{
    NotificationChannel Channel { get; }

    Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken);
}

/// <summary>What a sender needs. <see cref="Body"/> is HTML for email.</summary>
public sealed record OutgoingMessage(string Recipient, string Subject, string Body, string Language);
