using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using CarRental.Core.Notifications;
using CarRental.Web.Infrastructure.Notifications;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CarRental.Web.Tests.Notifications;

/// <summary>
/// The Smtp settings alone cover both mail servers (D53): smtp4dev in Development (no TLS, no sign-in) and the demo's
/// sandbox inbox (STARTTLS, user name and password). A small SMTP server in the test records what the sender does.
/// </summary>
public class SmtpConnectionTests
{
    [Fact]
    public async Task No_user_name_and_no_tls_sends_without_signing_in()
    {
        await using var server = new TestSmtpServer(startTls: false);
        await SendAsync(server, ("Security", "None"), ("UserName", ""), ("Password", ""));

        Assert.True(server.Received);
        Assert.False(server.Encrypted);
        Assert.Null(server.Credentials);
    }

    [Fact]
    public async Task User_name_password_and_starttls_signs_in_only_after_encrypting()
    {
        await using var server = new TestSmtpServer(startTls: true);
        await SendAsync(server, ("Security", "StartTls"), ("UserName", "inbox-user"), ("Password", "inbox-pass"));

        Assert.True(server.Received);
        Assert.True(server.Encrypted);
        Assert.Equal("\0inbox-user\0inbox-pass", server.Credentials);
    }

    [Fact]
    public async Task Starttls_never_falls_back_to_a_plain_connection()
    {
        await using var server = new TestSmtpServer(startTls: false);
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            SendAsync(server, ("Security", "StartTls"), ("UserName", "inbox-user"), ("Password", "inbox-pass")));

        Assert.False(server.Received);
        Assert.Null(server.Credentials);
    }

    /// <summary>Binds the settings as Program does, from text values.</summary>
    private static async Task SendAsync(TestSmtpServer server, params (string Key, string Value)[] settings)
    {
        var values = settings.ToDictionary(s => $"Smtp:{s.Key}", s => (string?)s.Value);
        values["Smtp:Host"] = "127.0.0.1";
        values["Smtp:Port"] = server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        values["Smtp:FromAddress"] = "from@test.local";
        var services = new ServiceCollection();
        services.AddOptions<SmtpOptions>().Bind(new ConfigurationBuilder().AddInMemoryCollection(values).Build().GetSection(SmtpOptions.SectionName)).ValidateDataAnnotations();
        await using var provider = services.BuildServiceProvider();

        var sender = new SmtpEmailSender(provider.GetRequiredService<IOptionsMonitor<SmtpOptions>>())
        {
            CertificateValidation = (_, certificate, _, _) => certificate?.GetCertHashString() == server.Certificate.GetCertHashString(),
        };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await sender.SendAsync(new OutgoingMessage("to@test.local", "Subject", "<p>Body</p>", "en"), timeout.Token);
    }

    /// <summary>One SMTP conversation on a free local port.</summary>
    private sealed class TestSmtpServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly bool _startTls;
        private readonly Task _conversation;

        public TestSmtpServer(bool startTls)
        {
            _startTls = startTls;
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            Certificate = X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null); // Windows TLS needs a stored key
            _listener.Start();
            _conversation = Task.Run(TalkAsync);
        }

        public X509Certificate2 Certificate { get; }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public bool Encrypted { get; private set; }

        public string? Credentials { get; private set; }

        public bool Received { get; private set; }

        public async ValueTask DisposeAsync()
        {
            _listener.Stop();
            try
            {
                await _conversation.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or TimeoutException)
            {
                // the client hung up
            }

            Certificate.Dispose();
        }

        private async Task TalkAsync()
        {
            using var client = await _listener.AcceptTcpClientAsync();
            Stream stream = client.GetStream();
            await ReplyAsync(stream, "220 test");
            while (await ReadLineAsync(stream) is { } line)
            {
                var command = line.Split(' ')[0].ToUpperInvariant();
                switch (command)
                {
                    case "EHLO":
                        await ReplyAsync(stream, Encrypted ? "250-test\r\n250 AUTH PLAIN" : _startTls ? "250-test\r\n250 STARTTLS" : "250 test");
                        break;
                    case "STARTTLS":
                        await ReplyAsync(stream, "220 go ahead");
                        var secure = new SslStream(stream);
                        await secure.AuthenticateAsServerAsync(Certificate);
                        stream = secure;
                        Encrypted = true;
                        break;
                    case "AUTH":
                        var parts = line.Split(' ');
                        if (parts.Length < 3)
                        {
                            await ReplyAsync(stream, "334 ");
                        }

                        Credentials = Encoding.UTF8.GetString(Convert.FromBase64String(parts.Length < 3 ? (await ReadLineAsync(stream))! : parts[2]));
                        await ReplyAsync(stream, "235 ok");
                        break;
                    case "DATA":
                        await ReplyAsync(stream, "354 go");
                        while (await ReadLineAsync(stream) is { } text && text != ".")
                        {
                        }

                        Received = true;
                        await ReplyAsync(stream, "250 ok");
                        break;
                    case "QUIT":
                        await ReplyAsync(stream, "221 bye");
                        return;
                    default:
                        await ReplyAsync(stream, "250 ok");
                        break;
                }
            }
        }

        private static async Task ReplyAsync(Stream stream, string text)
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes(text + "\r\n"));
            await stream.FlushAsync();
        }

        /// <summary>Byte by byte, so nothing of the TLS handshake is read ahead.</summary>
        private static async Task<string?> ReadLineAsync(Stream stream)
        {
            var line = new List<byte>();
            var one = new byte[1];
            while (await stream.ReadAsync(one) == 1)
            {
                if (one[0] == '\n')
                {
                    return Encoding.UTF8.GetString(line.ToArray()).TrimEnd('\r');
                }

                line.Add(one[0]);
            }

            return null;
        }
    }
}
