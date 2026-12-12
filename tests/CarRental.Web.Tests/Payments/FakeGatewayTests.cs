using System.Text;
using CarRental.Core.Billing;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Demo;
using CarRental.Core.Settings;
using CarRental.Web.Infrastructure.Payments;
using CarRental.Web.Tests.Demo;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Web.Tests.Payments;

// D34: the fake gateway signs its webhooks like a real one and is allowed only in Development or on the demo database.
public class FakeGatewayTests
{
    [Theory]
    [InlineData(true, true, false, false)]   // Development
    [InlineData(true, false, true, false)]   // database carries the demo marker
    [InlineData(true, false, false, true)]   // anywhere else: refused
    [InlineData(false, false, false, false)] // no fake gateway: nothing to check
    public void The_fake_gateway_is_allowed_only_in_Development_or_on_the_demo_database(bool fake, bool development, bool demoDatabase, bool refused)
    {
        var message = PaymentGatewaySetup.Refusal(fake, development, demoDatabase);

        Assert.Equal(refused, message is not null);
        if (refused)
        {
            Assert.Contains("never enable it in a client deployment", message);
        }
    }

    [Fact]
    public void A_client_deployment_with_the_fake_gateway_stops_at_startup_with_the_reason()
    {
        using var app = new FakeGatewayWithoutDemoFactory();
        try
        {
            // A client deployment after its migration step (D38), so the gateway check is what stops it.
            using (var migrated = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(app.ConnectionString).Options))
            {
                migrated.Database.Migrate();
            }

            var error = Assert.ThrowsAny<Exception>(() => app.Server);
            Assert.Contains(Chain(error), e => e is InvalidOperationException && e.Message.Contains("Payments:Gateway = Fake is allowed only in Development or on the demo database", StringComparison.Ordinal));
        }
        finally
        {
            using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(app.ConnectionString).Options);
            db.Database.EnsureDeleted();
        }
    }

    [Fact]
    public async Task A_completed_session_gives_a_signed_webhook_and_the_transaction_as_the_gateway_knows_it()
    {
        var clock = new Clock(TimeProvider.System, new FixedSettings());
        var gateway = new FakePaymentGateway(clock);
        var reference = Guid.NewGuid();
        var session = await gateway.CreateSessionAsync(new PaymentSessionRequestDto(reference, 342m, "EGP", clock.UtcNow.AddMinutes(30), "BK-1", "my/bookings"));
        var id = Guid.ParseExact(session.CheckoutUrl.Split("session=")[1], "N");
        Assert.StartsWith("fake-gateway/checkout?session=", session.CheckoutUrl);
        Assert.Equal(342m, gateway.OpenSession(id)!.Amount);

        var webhook = gateway.Complete(id, succeeded: true)!;
        Assert.Null(gateway.Complete(id, succeeded: false)); // once only
        Assert.Null(gateway.OpenSession(id));

        var notice = gateway.VerifyWebhook(webhook.Body, Headers(webhook.Signature));
        Assert.NotNull(notice);
        var transaction = await gateway.GetTransactionAsync(notice.TransactionId);
        Assert.Equal((reference, GatewayTransactionStatus.Succeeded, 342m, "EGP"), (transaction!.Reference, transaction.Status, transaction.Amount, transaction.Currency));

        // Tampered body, wrong or missing signature, another key: not verified.
        var tampered = Encoding.UTF8.GetBytes(webhook.BodyText.Replace("342", "1", StringComparison.Ordinal));
        Assert.Null(gateway.VerifyWebhook(tampered, Headers(webhook.Signature)));
        Assert.Null(gateway.VerifyWebhook(webhook.Body, Headers(new string('0', 64))));
        Assert.Null(gateway.VerifyWebhook(webhook.Body, new Dictionary<string, string>()));
        Assert.Null(new FakePaymentGateway(clock).VerifyWebhook(webhook.Body, Headers(webhook.Signature)));
        Assert.Null(await gateway.GetTransactionAsync("fake_unknown"));
    }

    [Fact]
    public async Task An_expired_session_cannot_be_paid()
    {
        var clock = new Clock(TimeProvider.System, new FixedSettings());
        var gateway = new FakePaymentGateway(clock);
        var session = await gateway.CreateSessionAsync(new PaymentSessionRequestDto(Guid.NewGuid(), 100m, "EGP", clock.UtcNow.AddSeconds(-1), "BK-2", "my/bookings"));
        var id = Guid.ParseExact(session.CheckoutUrl.Split("session=")[1], "N");

        Assert.Null(gateway.OpenSession(id));
        Assert.Null(gateway.Complete(id, succeeded: true));
        Assert.Null(gateway.Complete(Guid.NewGuid(), succeeded: true));
    }

    private static Dictionary<string, string> Headers(string signature) =>
        new(StringComparer.OrdinalIgnoreCase) { [FakePaymentGateway.SignatureHeader] = signature };

    private static IEnumerable<Exception> Chain(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
        {
            yield return e;
            if (e is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.SelectMany(Chain))
                {
                    yield return inner;
                }
            }
        }
    }

    private sealed class FixedSettings : IRuntimeSettings
    {
        public string TimeZoneId => "Africa/Cairo";

        public bool LanguageSwitcherVisible => true;

        public string DefaultLanguage => "ar";

        public string? LogoPath => null;

        public BrandTheme BrandTheme => BrandThemes.Default;

        public CompanyContact Contact => CompanyContact.None;

        public string? CompanyName(string language) => null;
    }

    /// <summary>Not Development, no demo seed: like a client deployment with the fake gateway switched on by mistake.</summary>
    private sealed class FakeGatewayWithoutDemoFactory : CarRentalWebFactory
    {
        protected override void AddSettings(IWebHostBuilder builder) => builder.UseSetting(PaymentGatewaySetup.ConfigKey, FakePaymentGateway.GatewayName);
    }
}

// The demo host (Demo:Seed, Payments:Gateway = Fake, not Development) starts because the seed marked its database.
public class FakeGatewayOnDemoTests : IClassFixture<DemoWebFactory>
{
    private readonly DemoWebFactory _app;

    public FakeGatewayOnDemoTests(DemoWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task The_demo_database_allows_the_fake_gateway()
    {
        Assert.IsType<FakePaymentGateway>(_app.Services.GetRequiredService<IPaymentGateway>());
        await using var db = await _app.DbAsync();
        Assert.True(await DemoSeeder.IsDemoDatabaseAsync(db));
    }
}
