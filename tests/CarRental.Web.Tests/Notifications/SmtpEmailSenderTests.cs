using CarRental.Core.Notifications;
using CarRental.Web.Infrastructure.Notifications;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;

namespace CarRental.Web.Tests.Notifications;

/// <summary>Which SMTP failures are permanent (no retry) and which stay retryable (D33).</summary>
public class SmtpEmailSenderTests
{
    [Theory]
    [InlineData(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, true)]        // 550
    [InlineData(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.ExceededStorageAllocation, true)]   // 552
    [InlineData(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxBusy, false)]              // 450: temporary
    [InlineData(SmtpErrorCode.SenderNotAccepted, SmtpStatusCode.MailboxUnavailable, false)]          // our config: fixable, retry
    [InlineData(SmtpErrorCode.UnexpectedStatusCode, SmtpStatusCode.ServiceNotAvailable, false)]      // 421
    public void Only_a_5xx_refusal_of_this_recipient_or_message_is_permanent(SmtpErrorCode error, SmtpStatusCode status, bool permanent)
    {
        Assert.Equal(permanent, SmtpEmailSender.IsPermanent(new SmtpCommandException(error, status, "refused")));
    }

    [Theory]
    [InlineData("not an address")]
    [InlineData("")]
    public async Task An_invalid_recipient_fails_permanently_before_connecting(string recipient)
    {
        var options = new StaticOptions(new SmtpOptions { Host = "smtp.invalid", FromAddress = "from@test.local" });
        var sender = new SmtpEmailSender(options);

        await Assert.ThrowsAsync<PermanentNotificationException>(() =>
            sender.SendAsync(new OutgoingMessage(recipient, "s", "b", "en"), CancellationToken.None));
    }

    private sealed class StaticOptions : IOptionsMonitor<SmtpOptions>
    {
        public StaticOptions(SmtpOptions value) => CurrentValue = value;

        public SmtpOptions CurrentValue { get; }

        public SmtpOptions Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<SmtpOptions, string?> listener) => null;
    }
}
