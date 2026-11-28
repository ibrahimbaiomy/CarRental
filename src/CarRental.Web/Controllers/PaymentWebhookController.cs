using CarRental.Core.Billing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CarRental.Web.Controllers;

/// <summary>
/// The payment gateway's webhook (D5, D34). Anonymous, so the signature is the only way in: the gateway checks
/// it over the raw body before anything is read. A verified notice is processed idempotently by
/// <see cref="OnlinePaymentService"/> and answered 200 whatever it changed, so the gateway stops retrying;
/// an unexpected error answers 500 so it tries again.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route(Path)]
public sealed class PaymentWebhookController : ControllerBase
{
    public const string Path = "api/payments/webhook";
    private const int MaxBodyBytes = 64 * 1024;

    private readonly IPaymentGateway? _gateway;
    private readonly OnlinePaymentService _payments;
    private readonly ILogger<PaymentWebhookController> _logger;

    public PaymentWebhookController(IEnumerable<IPaymentGateway> gateways, OnlinePaymentService payments, ILogger<PaymentWebhookController> logger)
    {
        _gateway = gateways.FirstOrDefault();
        _payments = payments;
        _logger = logger;
    }

    [HttpPost]
    [RequestSizeLimit(MaxBodyBytes)]
    public async Task<IActionResult> Post(CancellationToken cancellationToken)
    {
        if (_gateway is null)
        {
            return NotFound();
        }

        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer, cancellationToken);
        var headers = Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);

        var notice = _gateway.VerifyWebhook(buffer.ToArray(), headers);
        if (notice is null)
        {
            _logger.LogWarning("Payment webhook with an invalid signature from {Ip}", HttpContext.Connection.RemoteIpAddress);
            return Unauthorized();
        }

        var outcome = await _payments.ProcessAsync(notice.TransactionId, cancellationToken);
        _logger.LogInformation("Payment webhook processed: {Outcome}", outcome);
        return Ok();
    }
}
