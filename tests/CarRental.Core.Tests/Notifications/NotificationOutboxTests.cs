using CarRental.Core.Data.Seed;
using CarRental.Core.Notifications;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Notifications;

public sealed class NotificationFixture : IAsyncLifetime
{
    public CoreServicesFixture Core { get; } = new();

    public FakeEmailSender Sender { get; } = new();

    public async Task InitializeAsync()
    {
        Core.ConfigureServices = services => services.AddSingleton<INotificationSender>(Sender);
        await Core.InitializeAsync();
        await using var scope = Core.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
    }

    public Task DisposeAsync() => Core.DisposeAsync();
}

// Tests share one database and mutate the clock and sender: run them one at a time.
[Collection(nameof(NotificationOutboxTests))]
public class NotificationOutboxTests : IClassFixture<NotificationFixture>
{
    private readonly NotificationFixture _fixture;
    private readonly CoreServicesFixture _core;

    public NotificationOutboxTests(NotificationFixture fixture)
    {
        _fixture = fixture;
        _core = fixture.Core;
        _fixture.Sender.Fail = false;
    }

    [Fact]
    public void Render_replaces_placeholders_and_encodes_html_in_body()
    {
        var values = new Dictionary<string, string> { ["FullName"] = "<b>Ali</b>", ["Link"] = "https://x/?a=1&b=2" };

        Assert.Equal("Hi <b>Ali</b>", NotificationOutbox.Render("Hi {{FullName}}", values, htmlEncode: false));
        Assert.Equal("Hi &lt;b&gt;Ali&lt;/b&gt; https://x/?a=1&amp;b=2 {{Unknown}}",
            NotificationOutbox.Render("Hi {{ FullName }} {{Link}} {{Unknown}}", values, htmlEncode: true));
    }

    [Theory]
    [InlineData("ar", "تأكيد بريدك الإلكتروني")]
    [InlineData("en", "Confirm your email")]
    public async Task Enqueue_renders_the_template_in_the_given_language_without_saving(string language, string subject)
    {
        var outbox = _core.Services.GetRequiredService<NotificationOutbox>();
        await using var db = await _core.CreateDbContextAsync();

        var row = await outbox.EnqueueEmailAsync(db, NotificationTemplateKeys.ConfirmEmail, language, "r@test.local",
            new Dictionary<string, string> { ["FullName"] = "Sara", ["Link"] = "https://app/confirm" });

        Assert.Equal(subject, row.Subject);
        Assert.Contains("Sara", row.Body);
        Assert.Contains("https://app/confirm", row.Body);
        Assert.Equal(language, row.Language);
        Assert.Equal(NotificationStatus.Pending, row.Status);
        Assert.Equal(EntityState.Added, db.Entry(row).State); // caller saves in its own transaction
    }

    [Fact]
    public async Task Missing_template_is_a_real_error()
    {
        var outbox = _core.Services.GetRequiredService<NotificationOutbox>();
        await using var db = await _core.CreateDbContextAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            outbox.EnqueueEmailAsync(db, "No.Such.Key", "ar", "r@test.local", new Dictionary<string, string>()));
    }

    [Fact]
    public async Task Dispatcher_sends_pending_rows_and_marks_them_sent()
    {
        var id = await EnqueueAndSaveAsync("send.ok@test.local");

        await DispatchAsync();

        await using var db = await _core.CreateDbContextAsync();
        var row = await db.Notifications.SingleAsync(n => n.Id == id);
        Assert.Equal(NotificationStatus.Sent, row.Status);
        Assert.Equal(1, row.Attempts);
        Assert.NotNull(row.SentAt);
        Assert.Contains(_fixture.Sender.Sent, m => m.Recipient == "send.ok@test.local");
    }

    [Fact]
    public async Task Failed_send_is_retried_after_backoff_and_fails_permanently_after_max_attempts()
    {
        var id = await EnqueueAndSaveAsync("send.fail@test.local");
        _fixture.Sender.Fail = true;

        await DispatchAsync();
        var row = await LoadAsync(id);
        Assert.Equal(NotificationStatus.Pending, row.Status);
        Assert.Equal(1, row.Attempts);
        Assert.Contains("SMTP unavailable", row.Error);
        Assert.Equal(_core.Time.GetUtcNow().AddMinutes(1), row.NextAttemptAt);

        // Not due yet: nothing happens.
        await DispatchAsync();
        Assert.Equal(1, (await LoadAsync(id)).Attempts);

        for (var attempt = 2; attempt <= NotificationDispatcher.MaxAttempts; attempt++)
        {
            _core.Time.Advance(TimeSpan.FromHours(2));
            await DispatchAsync();
        }

        row = await LoadAsync(id);
        Assert.Equal(NotificationStatus.Failed, row.Status);
        Assert.Equal(NotificationDispatcher.MaxAttempts, row.Attempts);
        Assert.Null(row.NextAttemptAt);
    }

    [Fact]
    public async Task Template_seed_is_idempotent_and_keeps_edited_templates()
    {
        await using (var db = await _core.CreateDbContextAsync())
        {
            var template = await db.NotificationTemplates.SingleAsync(t => t.Key == NotificationTemplateKeys.ResetPassword && t.Language == "en");
            template.Subject = "Edited by client";
            await db.SaveChangesAsync();
        }

        await using (var scope = _core.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
        }

        await using (var db = await _core.CreateDbContextAsync())
        {
            Assert.Equal(NotificationTemplateSeeder.Defaults.Count, await db.NotificationTemplates.CountAsync());
            var template = await db.NotificationTemplates.SingleAsync(t => t.Key == NotificationTemplateKeys.ResetPassword && t.Language == "en");
            Assert.Equal("Edited by client", template.Subject);
        }
    }

    [Fact]
    public void Every_template_key_has_arabic_and_english_defaults()
    {
        var keys = typeof(NotificationTemplateKeys).GetFields().Select(f => (string)f.GetValue(null)!);

        foreach (var key in keys)
        {
            Assert.Contains(NotificationTemplateSeeder.Defaults, t => t.Key == key && t.Language == "ar");
            Assert.Contains(NotificationTemplateSeeder.Defaults, t => t.Key == key && t.Language == "en");
        }
    }

    private async Task<long> EnqueueAndSaveAsync(string recipient)
    {
        var outbox = _core.Services.GetRequiredService<NotificationOutbox>();
        await using var db = await _core.CreateDbContextAsync();
        var row = await outbox.EnqueueEmailAsync(db, NotificationTemplateKeys.ConfirmEmail, "en", recipient,
            new Dictionary<string, string> { ["FullName"] = "X", ["Link"] = "https://app" });
        await db.SaveChangesAsync();
        return row.Id;
    }

    private async Task DispatchAsync()
    {
        await using var scope = _core.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotificationDispatcher>().DispatchPendingAsync(CancellationToken.None);
    }

    private async Task<Notification> LoadAsync(long id)
    {
        await using var db = await _core.CreateDbContextAsync();
        return await db.Notifications.AsNoTracking().SingleAsync(n => n.Id == id);
    }
}
