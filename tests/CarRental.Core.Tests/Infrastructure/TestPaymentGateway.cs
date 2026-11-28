using System.Collections.Concurrent;
using CarRental.Core.Billing;

namespace CarRental.Core.Tests.Infrastructure;

/// <summary>Records the checkout sessions asked for; transactions are added by the tests.</summary>
public sealed class TestPaymentGateway : IPaymentGateway
{
    public ConcurrentQueue<PaymentSessionRequestDto> Sessions { get; } = new();

    public ConcurrentDictionary<string, GatewayTransactionDto> Transactions { get; } = new(StringComparer.Ordinal);

    public string Name => "Test";

    public Task<PaymentSessionDto> CreateSessionAsync(PaymentSessionRequestDto request, CancellationToken cancellationToken = default)
    {
        Sessions.Enqueue(request);
        return Task.FromResult(new PaymentSessionDto($"https://gateway.test/checkout/{request.Reference:N}"));
    }

    /// <summary>A notice is the transaction id itself as the body, with header "ok: yes".</summary>
    public GatewayNoticeDto? VerifyWebhook(byte[] body, IReadOnlyDictionary<string, string> headers) =>
        headers.TryGetValue("ok", out var ok) && ok == "yes" ? new GatewayNoticeDto(System.Text.Encoding.UTF8.GetString(body)) : null;

    public Task<GatewayTransactionDto?> GetTransactionAsync(string transactionId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Transactions.TryGetValue(transactionId, out var t) ? t : null);
}
