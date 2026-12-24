using System.ComponentModel.DataAnnotations;
using CarRental.Core.Notifications;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace CarRental.Web.Infrastructure.Notifications;

/// <summary>SMTP settings (section <c>Smtp</c>). Credentials go in user-secrets / environment (D18).</summary>
public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    [Required]
    public string Host { get; set; } = string.Empty;

    [Range(1, 65535)]
    public int Port { get; set; } = 587;

    /// <summary>None, Auto, StartTls, StartTlsWhenAvailable or SslOnConnect.</summary>
    public SecureSocketOptions Security { get; set; } = SecureSocketOptions.StartTls;

    public string? UserName { get; set; }

    public string? Password { get; set; }

    [Required]
    [EmailAddress]
    public string FromAddress { get; set; } = string.Empty;

    public string? FromName { get; set; }
}

/// <summary>Email channel of <see cref="INotificationSender"/> via MailKit (D6, D15). Throws on failure.</summary>
public sealed class SmtpEmailSender : INotificationSender
{
    private readonly IOptionsMonitor<SmtpOptions> _options;

    public SmtpEmailSender(IOptionsMonitor<SmtpOptions> options)
    {
        _options = options;
    }

    /// <summary>Tests only: trusts the test server's own certificate. Null = MailKit's normal checks.</summary>
    internal System.Net.Security.RemoteCertificateValidationCallback? CertificateValidation { get; init; }

    public NotificationChannel Channel => NotificationChannel.Email;

    public async Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        var options = _options.CurrentValue;

        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(options.FromName ?? string.Empty, options.FromAddress));
        if (!MailboxAddress.TryParse(message.Recipient, out var recipient))
        {
            throw new PermanentNotificationException("Invalid recipient address");
        }

        mime.To.Add(recipient);
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { HtmlBody = message.Body }.ToMessageBody();

        using var client = new SmtpClient { ServerCertificateValidationCallback = CertificateValidation };
        await client.ConnectAsync(options.Host, options.Port, options.Security, cancellationToken);

        if (!string.IsNullOrEmpty(options.UserName))
        {
            await client.AuthenticateAsync(options.UserName, options.Password ?? string.Empty, cancellationToken);
        }

        try
        {
            await client.SendAsync(mime, cancellationToken);
        }
        catch (SmtpCommandException ex) when (IsPermanent(ex))
        {
            throw new PermanentNotificationException($"SMTP {(int)ex.StatusCode} {ex.ErrorCode}", ex);
        }

        await client.DisconnectAsync(quit: true, cancellationToken);
    }

    /// <summary>
    /// A 5xx reply that refuses this recipient or this message: sending it again cannot succeed.
    /// Connection, authentication and 4xx (temporary) errors stay retryable.
    /// </summary>
    public static bool IsPermanent(SmtpCommandException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return (int)ex.StatusCode >= 500
            && ex.ErrorCode is SmtpErrorCode.RecipientNotAccepted or SmtpErrorCode.MessageNotAccepted;
    }
}
