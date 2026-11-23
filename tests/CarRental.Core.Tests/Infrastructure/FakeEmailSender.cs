using System.Collections.Concurrent;
using CarRental.Core.Notifications;

namespace CarRental.Core.Tests.Infrastructure;

/// <summary>Records sent emails; can be told to fail.</summary>
public sealed class FakeEmailSender : INotificationSender
{
    public ConcurrentQueue<OutgoingMessage> Sent { get; } = new();

    public bool Fail { get; set; }

    public NotificationChannel Channel => NotificationChannel.Email;

    public Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        if (Fail)
        {
            throw new InvalidOperationException("SMTP unavailable");
        }

        Sent.Enqueue(message);
        return Task.CompletedTask;
    }
}
