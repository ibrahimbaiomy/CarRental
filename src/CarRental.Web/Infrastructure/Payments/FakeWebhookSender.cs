using System.Net.Http.Headers;
using CarRental.Web.Controllers;

namespace CarRental.Web.Infrastructure.Payments;

/// <summary>
/// Delivers a fake gateway webhook to this app's webhook endpoint over HTTP, server to server, like a real
/// gateway would (D34). Tests point the named client at the in-memory server.
/// </summary>
public sealed class FakeWebhookSender
{
    public const string ClientName = "FakePaymentGateway";

    private readonly IHttpClientFactory _clients;
    private readonly ILogger<FakeWebhookSender> _logger;

    public FakeWebhookSender(IHttpClientFactory clients, ILogger<FakeWebhookSender> logger)
    {
        _clients = clients;
        _logger = logger;
    }

    /// <param name="appBaseUri">The app's own base address (the checkout page's request).</param>
    /// <returns>True when the webhook answered 2xx.</returns>
    public async Task<bool> SendAsync(Uri appBaseUri, FakeWebhook webhook, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(appBaseUri, PaymentWebhookController.Path))
        {
            Content = new ByteArrayContent(webhook.Body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add(FakePaymentGateway.SignatureHeader, webhook.Signature);
        try
        {
            using var response = await _clients.CreateClient(ClientName).SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Fake gateway webhook answered {Status}", (int)response.StatusCode);
            }

            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Fake gateway webhook could not be delivered");
            return false;
        }
    }
}
