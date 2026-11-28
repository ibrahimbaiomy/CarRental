namespace CarRental.Core.Billing;

/// <summary>
/// The online payment provider (D34). Implemented in CarRental.Web: today only the fake gateway for Development
/// and the demo; a real provider (Paymob) is added when a client signs up. Nothing here trusts a webhook
/// payload: the webhook only says which transaction to look at, and <see cref="GetTransactionAsync"/> gives
/// its status, amount and currency from the gateway itself (D45).
/// </summary>
public interface IPaymentGateway
{
    /// <summary>Short provider name, for logs.</summary>
    string Name { get; }

    /// <summary>Starts a checkout for one payment row; the renter is sent to the returned URL.</summary>
    Task<PaymentSessionDto> CreateSessionAsync(PaymentSessionRequestDto request, CancellationToken cancellationToken = default);

    /// <summary>Checks the webhook signature. Null when the signature or the body is not valid.</summary>
    GatewayNoticeDto? VerifyWebhook(byte[] body, IReadOnlyDictionary<string, string> headers);

    /// <summary>The transaction as the gateway knows it, or null when it does not know it.</summary>
    Task<GatewayTransactionDto?> GetTransactionAsync(string transactionId, CancellationToken cancellationToken = default);
}

public static class PaymentCurrency
{
    /// <summary>All amounts are EGP.</summary>
    public const string Code = "EGP";
}

/// <param name="Reference">The payment row's random reference (D48), never the booking id.</param>
/// <param name="ExpiresAt">The checkout stops accepting payment at this time (D45: at most PendingExpiryMinutes from now).</param>
/// <param name="ReturnPath">App-relative path the renter comes back to.</param>
public sealed record PaymentSessionRequestDto(Guid Reference, decimal Amount, string Currency, DateTimeOffset ExpiresAt, string Description, string ReturnPath);

/// <param name="CheckoutUrl">Absolute, or app-relative for the fake gateway.</param>
public sealed record PaymentSessionDto(string CheckoutUrl);

/// <summary>What a verified webhook announces: only the transaction to look up.</summary>
public sealed record GatewayNoticeDto(string TransactionId);

public enum GatewayTransactionStatus
{
    Pending,
    Succeeded,
    Failed,
}

public sealed record GatewayTransactionDto(string TransactionId, Guid Reference, GatewayTransactionStatus Status, decimal Amount, string Currency);
