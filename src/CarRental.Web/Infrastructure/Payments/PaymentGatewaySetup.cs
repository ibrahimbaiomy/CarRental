using CarRental.Core.Billing;
using CarRental.Core.Data;
using CarRental.Core.Demo;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Web.Infrastructure.Payments;

/// <summary>
/// <c>Payments:Gateway</c> (D34): <c>None</c> (default: no online payment) or <c>Fake</c>. The fake gateway is
/// allowed only in Development or on a database the demo seed filled (<c>Demo.SeededAt</c>, D53); anywhere
/// else startup stops. A real provider is added when a client signs up.
/// </summary>
public static class PaymentGatewaySetup
{
    public const string ConfigKey = "Payments:Gateway";
    public const string None = "None";

    public static void AddPaymentGateway(this WebApplicationBuilder builder)
    {
        var gateway = Configured(builder.Configuration);
        if (string.Equals(gateway, FakePaymentGateway.GatewayName, StringComparison.OrdinalIgnoreCase))
        {
            builder.Services.AddSingleton<FakePaymentGateway>();
            builder.Services.AddSingleton<IPaymentGateway>(sp => sp.GetRequiredService<FakePaymentGateway>());
            builder.Services.AddHttpClient(FakeWebhookSender.ClientName);
            builder.Services.AddSingleton<FakeWebhookSender>();
        }
        else if (!string.Equals(gateway, None, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"{ConfigKey} '{gateway}' is not supported; use '{None}' or '{FakePaymentGateway.GatewayName}'.");
        }
    }

    /// <summary>Runs after the database is migrated and seeded, so a new demo database already carries its marker.</summary>
    public static async Task EnsureAllowedAsync(IServiceProvider services, IHostEnvironment environment)
    {
        var fake = services.GetService<FakePaymentGateway>() is not null;
        var demoDatabase = false;
        if (fake && !environment.IsDevelopment())
        {
            await using var scope = services.CreateAsyncScope();
            await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
            demoDatabase = await DemoSeeder.IsDemoDatabaseAsync(db);
        }

        if (Refusal(fake, environment.IsDevelopment(), demoDatabase) is string message)
        {
            throw new InvalidOperationException(message);
        }
    }

    /// <returns>Why startup must stop, or null when the configured gateway is allowed here.</returns>
    internal static string? Refusal(bool fakeGateway, bool isDevelopment, bool isDemoDatabase) =>
        fakeGateway && !isDevelopment && !isDemoDatabase
            ? $"{ConfigKey} = {FakePaymentGateway.GatewayName} is allowed only in Development or on the demo database " +
              $"(filled by {DemoSeeder.SeedFlag}, AppSetting {DemoSeeder.MarkerKey}). It takes no real money: never enable it in a client deployment."
            : null;

    private static string Configured(IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration[ConfigKey]) ? None : configuration[ConfigKey]!.Trim();
}
