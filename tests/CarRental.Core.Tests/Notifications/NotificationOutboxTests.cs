using CarRental.Core.Data.Seed;
using CarRental.Core.Notifications;
using CarRental.Core.Common;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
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
        _fixture.Sender.FailPermanently = false;
        _core.CurrentUser.SetRoles(AppRoles.Admin);
    }

    [Fact]
    public async Task On_a_database_without_the_demo_marker_example_com_emails_are_sent_like_any_other()
    {
        // Only a demo database (D53) holds them back; a client deployment never does.
        var outbox = _core.Services.GetRequiredService<NotificationOutbox>();
        await using var db = await _core.CreateDbContextAsync();
        var row = await outbox.EnqueueEmailAsync(db, NotificationTemplateKeys.ConfirmEmail, "en", "someone@example.com",
            new Dictionary<string, string> { ["FullName"] = "Sara", ["Link"] = "https://app/confirm" });
        Assert.Equal(NotificationStatus.Pending, row.Status);
        Assert.False(row.IsDemoSeed);
    }

    [Fact]
    public async Task Enqueue_encodes_user_entered_values_in_the_branded_layout_with_the_link_as_a_button()
    {
        await using (var db = await _core.CreateDbContextAsync())
        {
            var settings = await db.RentalSettings.SingleAsync();
            settings.CompanyNameEn = "Nile <Cars>";
            settings.LogoPath = "logo.webp";
            await db.SaveChangesAsync();
        }

        var outbox = _core.Services.GetRequiredService<NotificationOutbox>();
        await using var context = await _core.CreateDbContextAsync();
        var row = await outbox.EnqueueEmailAsync(context, NotificationTemplateKeys.ConfirmEmail, "en", "r@test.local",
            new Dictionary<string, string> { ["FullName"] = "<a href=\"https://evil.test\">Sara</a>", ["Link"] = "https://app/confirm?a=1&b=2" });

        Assert.DoesNotContain("<a href=\"https://evil.test\"", row.Body);
        Assert.Contains("&lt;a href=&quot;https://evil.test&quot;&gt;Sara&lt;/a&gt;", row.Body);
        Assert.Contains("<a href=\"https://app/confirm?a=1&amp;b=2\"", row.Body);
        Assert.Contains(">Confirm email</a>", row.Body);
        Assert.Contains("Nile &lt;Cars&gt;", row.Body);
        Assert.Contains($"<img src=\"{TestAccountLinkBuilder.BaseUrl}media/logo.webp\"", row.Body);
        Assert.Contains("dir=\"ltr\"", row.Body);
    }

    [Fact]
    public async Task Seed_replaces_stored_templates_of_an_older_format_once()
    {
        await using (var db = await _core.CreateDbContextAsync())
        {
            var template = await db.NotificationTemplates.SingleAsync(t => t.Key == NotificationTemplateKeys.BookingConfirmed && t.Language == "ar");
            template.Body = "<div dir=\"rtl\"><p>old html</p></div>";
            var marker = await db.AppSettings.SingleAsync(a => a.Key == CarRental.Core.Settings.AppSettingKeys.TemplateFormat);
            marker.Value = "1";
            await db.SaveChangesAsync();
        }

        await using (var scope = _core.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
        }

        await using (var db = await _core.CreateDbContextAsync())
        {
            var template = await db.NotificationTemplates.SingleAsync(t => t.Key == NotificationTemplateKeys.BookingConfirmed && t.Language == "ar");
            Assert.Equal(NotificationTemplateSeeder.DefaultFor(template.Key, template.Language)!.Body, template.Body);
            Assert.Equal(NotificationTemplateSeeder.FormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
                (await db.AppSettings.SingleAsync(a => a.Key == CarRental.Core.Settings.AppSettingKeys.TemplateFormat)).Value);
            Assert.DoesNotContain(await db.NotificationTemplates.Select(t => t.Body).ToListAsync(), b => b.Contains('<'));
        }
    }

    [Fact]
    public async Task Seed_adds_the_open_button_only_to_unedited_operations_templates()
    {
        var created = NotificationTemplateSeeder.DefaultFor(NotificationTemplateKeys.BookingCreated, "ar")!;
        var overdue = NotificationTemplateSeeder.DefaultFor(NotificationTemplateKeys.BookingOverdue, "en")!;
        var confirmed = NotificationTemplateSeeder.DefaultFor(NotificationTemplateKeys.BookingConfirmed, "ar")!;
        await using (var db = await _core.CreateDbContextAsync())
        {
            // As a format-2 database left them: one unedited, one edited by an admin, one renter template edited.
            (await TemplateAsync(db, created)).Body = NotificationTemplateSeeder.PreviousBody(NotificationTemplateSeeder.Format3Body(created));
            (await TemplateAsync(db, overdue)).Body = "Edited by the admin: {{Number}}";
            (await TemplateAsync(db, confirmed)).Body = "Edited renter text {{Number}}";
            (await db.AppSettings.SingleAsync(a => a.Key == CarRental.Core.Settings.AppSettingKeys.TemplateFormat)).Value = "2";
            await db.SaveChangesAsync();
        }

        Assert.DoesNotContain("{{Link}}", NotificationTemplateSeeder.PreviousBody(NotificationTemplateSeeder.Format3Body(created)));

        await using (var scope = _core.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
        }

        await using (var db = await _core.CreateDbContextAsync())
        {
            Assert.Equal(created.Body, (await TemplateAsync(db, created)).Body);
            Assert.Equal("Edited by the admin: {{Number}}", (await TemplateAsync(db, overdue)).Body);
            Assert.Equal("Edited renter text {{Number}}", (await TemplateAsync(db, confirmed)).Body);
            Assert.Equal(NotificationTemplateSeeder.FormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
                (await db.AppSettings.SingleAsync(a => a.Key == CarRental.Core.Settings.AppSettingKeys.TemplateFormat)).Value);

            // Leave the shared database as the seed would.
            (await TemplateAsync(db, overdue)).Body = overdue.Body;
            (await TemplateAsync(db, confirmed)).Body = confirmed.Body;
            await db.SaveChangesAsync();
        }

        static Task<NotificationTemplate> TemplateAsync(CarRental.Core.Data.AppDbContext db, NotificationTemplate t) =>
            db.NotificationTemplates.SingleAsync(x => x.Key == t.Key && x.Language == t.Language);
    }

    [Fact]
    public async Task Seed_adds_the_delivery_lines_only_to_unedited_booking_templates()
    {
        var created = NotificationTemplateSeeder.DefaultFor(NotificationTemplateKeys.BookingCreated, "en")!;
        var confirmed = NotificationTemplateSeeder.DefaultFor(NotificationTemplateKeys.BookingConfirmed, "en")!;
        Assert.Contains("{{Delivery}}", created.Body);
        Assert.DoesNotContain("{{Collection}}", NotificationTemplateSeeder.Format3Body(created));
        await using (var db = await _core.CreateDbContextAsync())
        {
            // As a format-3 database left them: one unedited, one edited by an admin.
            (await TemplateAsync(db, created)).Body = NotificationTemplateSeeder.Format3Body(created);
            (await TemplateAsync(db, confirmed)).Body = "Edited renter text {{Number}}";
            (await db.AppSettings.SingleAsync(a => a.Key == CarRental.Core.Settings.AppSettingKeys.TemplateFormat)).Value = "3";
            await db.SaveChangesAsync();
        }

        await using (var scope = _core.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
        }

        await using (var db = await _core.CreateDbContextAsync())
        {
            Assert.Equal(created.Body, (await TemplateAsync(db, created)).Body);
            Assert.Equal("Edited renter text {{Number}}", (await TemplateAsync(db, confirmed)).Body);
            Assert.Equal("4", (await db.AppSettings.SingleAsync(a => a.Key == CarRental.Core.Settings.AppSettingKeys.TemplateFormat)).Value);

            (await TemplateAsync(db, confirmed)).Body = confirmed.Body; // leave the shared database as the seed would
            await db.SaveChangesAsync();
        }

        static Task<NotificationTemplate> TemplateAsync(CarRental.Core.Data.AppDbContext db, NotificationTemplate t) =>
            db.NotificationTemplates.SingleAsync(x => x.Key == t.Key && x.Language == t.Language);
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
    public async Task Overlapping_workers_send_each_email_once()
    {
        // IIS starts the new process before the old one ends (D73): both workers read the same pending rows.
        var recipients = Enumerable.Range(0, 5).Select(i => $"overlap{i}.{Guid.NewGuid():N}@test.local").ToList();
        foreach (var recipient in recipients)
        {
            await EnqueueAndSaveAsync(recipient);
        }

        _fixture.Sender.Delay = TimeSpan.FromMilliseconds(200);
        try
        {
            await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(DispatchAsync)));
        }
        finally
        {
            _fixture.Sender.Delay = TimeSpan.Zero;
        }

        await DispatchAsync(); // whatever a worker skipped
        Assert.All(recipients, r => Assert.Equal(1, _fixture.Sender.Sent.Count(m => m.Recipient == r)));
    }

    [Fact]
    public async Task A_row_whose_worker_stopped_while_sending_is_sent_again_after_the_claim_ends()
    {
        var id = await EnqueueAndSaveAsync("stopped@test.local");
        _fixture.Sender.Delay = TimeSpan.FromSeconds(30);
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await using var scope = _core.CreateScope();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                scope.ServiceProvider.GetRequiredService<NotificationDispatcher>().DispatchPendingAsync(stop.Token));
        }
        finally
        {
            _fixture.Sender.Delay = TimeSpan.Zero;
        }

        await DispatchAsync(); // still claimed
        Assert.Equal(NotificationStatus.Pending, (await LoadAsync(id)).Status);

        _core.Time.Advance(NotificationDispatcher.ClaimDuration);
        await DispatchAsync();
        Assert.Equal(NotificationStatus.Sent, (await LoadAsync(id)).Status);
        Assert.Single(_fixture.Sender.Sent, m => m.Recipient == "stopped@test.local");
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

    [Fact]
    public async Task Permanent_failure_fails_the_row_at_once_without_backoff()
    {
        var id = await EnqueueAndSaveAsync("send.refused@test.local");
        _fixture.Sender.FailPermanently = true;

        await DispatchAsync();

        var row = await LoadAsync(id);
        Assert.Equal(NotificationStatus.Failed, row.Status);
        Assert.Equal(1, row.Attempts);
        Assert.Null(row.NextAttemptAt);
        Assert.Contains("Recipient refused", row.Error);
    }

    [Fact]
    public async Task Admin_retry_requeues_a_failed_row_with_attempts_reset_and_it_is_sent()
    {
        var id = await EnqueueAndSaveAsync("retry.ok@test.local");
        _fixture.Sender.FailPermanently = true;
        await DispatchAsync();
        _fixture.Sender.FailPermanently = false;

        await using var scope = _core.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<NotificationAdminService>();
        var failed = await LoadAsync(id);
        Assert.True((await admin.RetryAsync(id, failed.RowVersion)).IsSuccess);

        var row = await LoadAsync(id);
        Assert.Equal(NotificationStatus.Pending, row.Status);
        Assert.Equal(0, row.Attempts);
        Assert.Null(row.NextAttemptAt);

        await DispatchAsync();
        row = await LoadAsync(id);
        Assert.Equal(NotificationStatus.Sent, row.Status);
        Assert.Equal(1, row.Attempts);
        Assert.Null(row.Error);
    }

    [Fact]
    public async Task Retry_refuses_a_row_that_is_not_failed_or_changed_since_it_was_loaded()
    {
        await using var scope = _core.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<NotificationAdminService>();
        var pendingId = await EnqueueAndSaveAsync("retry.pending@test.local");
        var pending = await LoadAsync(pendingId);
        Assert.Equal(NotificationErrors.NotFailed, (await admin.RetryAsync(pendingId, pending.RowVersion)).Errors.Single().Code);

        var id = await EnqueueAndSaveAsync("retry.stale@test.local");
        var stale = await LoadAsync(id); // version before the failed attempt
        _fixture.Sender.FailPermanently = true;
        await DispatchAsync();

        Assert.Equal(CommonErrors.ConcurrencyConflict, (await admin.RetryAsync(id, stale.RowVersion)).Errors.Single().Code);
        Assert.Equal(CommonErrors.NotFound, (await admin.RetryAsync(long.MaxValue, stale.RowVersion)).Errors.Single().Code);
        Assert.Equal(NotificationStatus.Failed, (await LoadAsync(id)).Status);
    }

    [Theory]
    [InlineData(AppRoles.Operations)]
    [InlineData(AppRoles.Accountant)]
    [InlineData(AppRoles.Reception)]
    [InlineData(AppRoles.Customer)]
    public async Task Only_admin_may_list_count_or_retry(string role)
    {
        var id = await EnqueueAndSaveAsync("retry.role@test.local");
        _fixture.Sender.FailPermanently = true;
        await DispatchAsync();
        var row = await LoadAsync(id);

        _core.CurrentUser.SetRoles(role);
        await using var scope = _core.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<NotificationAdminService>();

        Assert.Equal(CommonErrors.Forbidden, (await admin.ListAsync(new NotificationFilterDto())).Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden, (await admin.CountsAsync()).Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden, (await admin.RetryAsync(id, row.RowVersion)).Errors.Single().Code);
        Assert.Equal(NotificationStatus.Failed, (await LoadAsync(id)).Status);
    }

    [Fact]
    public async Task List_filters_by_status_key_search_and_local_day_newest_first()
    {
        var first = await EnqueueAndSaveAsync("list.one@filter.local");
        var second = await EnqueueAndSaveAsync("list.two@filter.local");
        _fixture.Sender.FailPermanently = true;
        await DispatchAsync();

        await using var scope = _core.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<NotificationAdminService>();
        var today = scope.ServiceProvider.GetRequiredService<IClock>().Today;

        var page = (await admin.ListAsync(new NotificationFilterDto
        {
            Search = "@filter.local",
            Status = NotificationStatus.Failed,
            TemplateKey = NotificationTemplateKeys.ConfirmEmail,
            CreatedFrom = today,
            CreatedTo = today,
        })).Value;
        Assert.Equal([second, first], page.Items.Select(i => i.Id));
        Assert.All(page.Items, i => Assert.Equal(1, i.Attempts));

        Assert.Empty((await admin.ListAsync(new NotificationFilterDto { Search = "@filter.local", Status = NotificationStatus.Sent })).Value.Items);
        Assert.Empty((await admin.ListAsync(new NotificationFilterDto { Search = "@filter.local", TemplateKey = NotificationTemplateKeys.ResetPassword })).Value.Items);
        Assert.Empty((await admin.ListAsync(new NotificationFilterDto { Search = "@filter.local", CreatedFrom = today.AddDays(1) })).Value.Items);
        Assert.Empty((await admin.ListAsync(new NotificationFilterDto { Search = "@filter.local", CreatedTo = today.AddDays(-1) })).Value.Items);

        Assert.True((await admin.CountsAsync()).Value.Failed >= 2);
    }

    [Fact]
    public void All_template_keys_lists_every_constant()
    {
        var constants = typeof(NotificationTemplateKeys).GetFields().Select(f => (string)f.GetValue(null)!).ToList();
        Assert.Equal(constants, NotificationTemplateKeys.All);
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
