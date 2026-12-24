using System.Collections.Concurrent;
using CarRental.Core.Notifications;

namespace CarRental.Core.Tests.Infrastructure;

/// <summary>Records sent emails; can be told to fail.</summary>
public sealed class FakeEmailSender : INotificationSender
{
    public ConcurrentQueue<OutgoingMessage> Sent { get; } = new();

    public bool Fail { get; set; }

    /// <summary>Fail with a <see cref="PermanentNotificationException"/> (for example an address the server refuses).</summary>
    public bool FailPermanently { get; set; }

    /// <summary>How long a send takes, so two workers overlap (a real SMTP server is slow).</summary>
    public TimeSpan Delay { get; set; }

    public NotificationChannel Channel => NotificationChannel.Email;

    public async Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, cancellationToken);
        }

        if (FailPermanently)
        {
            throw new PermanentNotificationException("Recipient refused");
        }

        if (Fail)
        {
            throw new InvalidOperationException("SMTP unavailable");
        }

        Sent.Enqueue(message);
    }
}
