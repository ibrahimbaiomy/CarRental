using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CarRental.Core.Billing;
using CarRental.Core.Common;

namespace CarRental.Web.Infrastructure.Payments;

/// <summary>
/// Stand-in gateway for Development and the demo (D34, D53); never in a client deployment
/// (<see cref="PaymentGatewaySetup"/>). Sessions and transactions live in memory. Its checkout page completes a
/// session as paid or failed and sends a webhook signed with HMAC-SHA256 over the raw body (key made at startup),
/// which the webhook checks like a real one: signature first, then the transaction looked up here.
/// </summary>
public sealed class FakePaymentGateway : IPaymentGateway
{
    public const string GatewayName = "Fake";
    public const string SignatureHeader = "X-Fake-Signature";

    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    private readonly ConcurrentDictionary<Guid, FakeSession> _sessions = new();
    private readonly ConcurrentDictionary<string, GatewayTransactionDto> _transactions = new(StringComparer.Ordinal);
    private readonly IClock _clock;

    public FakePaymentGateway(IClock clock)
    {
        _clock = clock;
    }

    public string Name => GatewayName;

    public Task<PaymentSessionDto> CreateSessionAsync(PaymentSessionRequestDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var id = Guid.NewGuid();
        _sessions[id] = new FakeSession(id, request);
        return Task.FromResult(new PaymentSessionDto($"fake-gateway/checkout?session={id:N}"));
    }

    public GatewayNoticeDto? VerifyWebhook(byte[] body, IReadOnlyDictionary<string, string> headers)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(headers);
        if (!headers.TryGetValue(SignatureHeader, out var signature) || !IsHex(signature)
            || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(signature), Sign(body)))
        {
            return null;
        }

        try
        {
            var notice = JsonSerializer.Deserialize<FakeWebhookBody>(body);
            return string.IsNullOrWhiteSpace(notice?.TransactionId) ? null : new GatewayNoticeDto(notice.TransactionId);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public Task<GatewayTransactionDto?> GetTransactionAsync(string transactionId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_transactions.TryGetValue(transactionId, out var transaction) ? transaction : null);

    /// <summary>The open session for the checkout page, or null when unknown, completed or expired.</summary>
    public PaymentSessionRequestDto? OpenSession(Guid sessionId) =>
        _sessions.TryGetValue(sessionId, out var session) && !session.Completed && _clock.UtcNow < session.Request.ExpiresAt
            ? session.Request
            : null;

    /// <summary>
    /// Completes an open session as the checkout page does ("Pay succeeds" / "Pay fails"): records the
    /// transaction and returns the signed webhook to send. Null when the session is not open.
    /// </summary>
    public FakeWebhook? Complete(Guid sessionId, bool succeeded)
    {
        if (!_sessions.TryGetValue(sessionId, out var session) || _clock.UtcNow >= session.Request.ExpiresAt)
        {
            return null;
        }

        lock (session)
        {
            if (session.Completed)
            {
                return null;
            }

            session.Completed = true;
        }

        var request = session.Request;
        return Record(new GatewayTransactionDto($"fake_{Guid.NewGuid():N}", request.Reference,
            succeeded ? GatewayTransactionStatus.Succeeded : GatewayTransactionStatus.Failed, request.Amount, request.Currency));
    }

    /// <summary>Records any transaction and signs its webhook (tests: wrong amount or currency, replays).</summary>
    public FakeWebhook Record(GatewayTransactionDto transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        _transactions[transaction.TransactionId] = transaction;
        var body = JsonSerializer.SerializeToUtf8Bytes(new FakeWebhookBody(
            transaction.TransactionId,
            transaction.Reference.ToString("N"),
            transaction.Status == GatewayTransactionStatus.Succeeded,
            transaction.Amount.ToString(CultureInfo.InvariantCulture),
            transaction.Currency));
        return new FakeWebhook(body, Convert.ToHexString(Sign(body)));
    }

    private byte[] Sign(byte[] body) => HMACSHA256.HashData(_key, body);

    private static bool IsHex(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);

    private sealed class FakeSession
    {
        public FakeSession(Guid id, PaymentSessionRequestDto request)
        {
            Id = id;
            Request = request;
        }

        public Guid Id { get; }

        public PaymentSessionRequestDto Request { get; }

        public bool Completed { get; set; }
    }

    /// <summary>Webhook body. Like a real gateway's it carries more than the webhook uses; only the id is trusted.</summary>
    private sealed record FakeWebhookBody(string TransactionId, string Reference, bool Success, string Amount, string Currency);
}

/// <summary>A signed fake webhook: the raw body and the value of <see cref="FakePaymentGateway.SignatureHeader"/>.</summary>
public sealed record FakeWebhook(byte[] Body, string Signature)
{
    public string BodyText => Encoding.UTF8.GetString(Body);
}
