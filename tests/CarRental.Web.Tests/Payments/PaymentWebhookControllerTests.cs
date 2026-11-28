using System.Net;
using System.Net.Http.Headers;
using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Web.Controllers;
using CarRental.Web.Infrastructure.Payments;
using CarRental.Web.Tests.Demo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Web.Tests.Payments;

// D34: the webhook endpoint of the real app, fed by the fake gateway (the demo host allows it).
public class PaymentWebhookControllerTests : IClassFixture<DemoWebFactory>
{
    private readonly DemoWebFactory _app;

    public PaymentWebhookControllerTests(DemoWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task A_signed_webhook_is_applied_once_and_anything_unsigned_is_refused()
    {
        var gateway = _app.Services.GetRequiredService<FakePaymentGateway>();
        var (bookingId, reference) = await PendingOnlinePaymentAsync(100m);
        var session = await gateway.CreateSessionAsync(new PaymentSessionRequestDto(reference, 100m, PaymentCurrency.Code, _app.Clock.UtcNow.AddMinutes(30), "BK", "my/bookings"));
        var webhook = gateway.Complete(Guid.ParseExact(session.CheckoutUrl.Split("session=")[1], "N"), succeeded: true)!;
        var browser = _app.CreateBrowser();

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.SendAsync(Post(webhook.Body, signature: null))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.SendAsync(Post(webhook.Body, new string('a', 64)))).StatusCode);
        Assert.Equal(PaymentStatus.Pending, (await PaymentAsync(reference)).Status);

        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(Post(webhook.Body, webhook.Signature))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(Post(webhook.Body, webhook.Signature))).StatusCode); // repeat: no change

        var payment = await PaymentAsync(reference);
        Assert.Equal((PaymentStatus.Succeeded, 100m), (payment.Status, payment.Amount));
        await using var db = await _app.DbAsync();
        Assert.Single(await db.Payments.Where(p => p.BookingId == bookingId && p.Method == PaymentMethod.Online && p.Status == PaymentStatus.Succeeded).ToListAsync());
    }

    private static HttpRequestMessage Post(byte[] body, string? signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, PaymentWebhookController.Path) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        if (signature is not null)
        {
            request.Headers.Add(FakePaymentGateway.SignatureHeader, signature);
        }

        return request;
    }

    /// <summary>A started online payment on the demo's confirmed booking with an open deadline (as the renter's Pay button leaves it).</summary>
    private async Task<(int BookingId, Guid Reference)> PendingOnlinePaymentAsync(decimal amount)
    {
        await using var db = await _app.DbAsync();
        var now = _app.Clock.UtcNow;
        var booking = await db.Bookings.FirstAsync(b => b.Status == BookingStatus.Confirmed && b.ExpiresAt > now);
        var invoice = await db.Invoices.SingleAsync(i => i.BookingId == booking.Id && i.Status != InvoiceStatus.Void);
        var reference = Guid.NewGuid();
        db.Payments.Add(new Payment
        {
            BookingId = booking.Id,
            InvoiceId = invoice.Id,
            Kind = PaymentKind.Payment,
            Method = PaymentMethod.Online,
            Status = PaymentStatus.Pending,
            Amount = amount,
            PaidAt = now,
            GatewayReference = reference,
        });
        await db.SaveChangesAsync();
        return (booking.Id, reference);
    }

    private async Task<Payment> PaymentAsync(Guid reference)
    {
        await using var db = await _app.DbAsync();
        return await db.Payments.AsNoTracking().SingleAsync(p => p.GatewayReference == reference);
    }
}
