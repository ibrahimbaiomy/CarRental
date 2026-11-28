using CarRental.Core.Common;
using CarRental.Core.Data.Seed;
using CarRental.Core.Notifications;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Notifications;

// Shares one database and mutates templates and roles: one test at a time.
[Collection(nameof(NotificationTemplateServiceTests))]
public class NotificationTemplateServiceTests : IClassFixture<NotificationFixture>
{
    private readonly CoreServicesFixture _core;

    public NotificationTemplateServiceTests(NotificationFixture fixture)
    {
        _core = fixture.Core;
        _core.CurrentUser.SetRoles(AppRoles.Admin);
    }

    [Fact]
    public void Every_key_has_a_catalog_entry_and_every_default_passes_its_rules()
    {
        foreach (var key in NotificationTemplateKeys.All)
        {
            var info = NotificationTemplateCatalog.Find(key);
            Assert.NotNull(info);
            foreach (var language in new[] { "ar", "en" })
            {
                var template = NotificationTemplateSeeder.DefaultFor(key, language);
                Assert.NotNull(template);
                Assert.Empty(NotificationTemplateService.Validate(info!, template!.Subject, template.Body));
                Assert.DoesNotContain('<', template.Body); // plain text only
                Assert.All(info!.Placeholders, p => Assert.True(NotificationTemplateCatalog.SampleValues(language).ContainsKey(p), $"{key}: no sample for {p}"));
            }
        }
    }

    [Fact]
    public void Validation_rejects_unknown_placeholders_a_link_in_the_subject_a_missing_link_and_a_multi_line_subject()
    {
        var account = NotificationTemplateCatalog.Find(NotificationTemplateKeys.ResetPassword)!;
        var booking = NotificationTemplateCatalog.Find(NotificationTemplateKeys.BookingConfirmed)!;

        var errors = NotificationTemplateService.Validate(account, "Reset {{Link}}", "Hello {{FullName}} {{Total}}");
        Assert.Contains(errors, e => e.Code == NotificationTemplateErrors.LinkNotInSubject);
        Assert.Contains(errors, e => e.Code == NotificationTemplateErrors.UnknownPlaceholder && e.Field == "Total");
        Assert.Contains(errors, e => e.Code == NotificationTemplateErrors.RequiredPlaceholderMissing && e.Field == "Link");

        Assert.Contains(NotificationTemplateService.Validate(booking, "a\nb", "x"), e => e.Code == NotificationTemplateErrors.SubjectOneLine);
        Assert.Contains(NotificationTemplateService.Validate(booking, " ", " "), e => e.Code == NotificationTemplateErrors.SubjectRequired);
        Assert.Contains(NotificationTemplateService.Validate(booking, "s", ""), e => e.Code == NotificationTemplateErrors.BodyRequired);
        Assert.Contains(NotificationTemplateService.Validate(booking, new string('s', 201), "x"), e => e.Code == NotificationTemplateErrors.SubjectTooLong);
        Assert.Contains(NotificationTemplateService.Validate(booking, "s", new string('b', 4001)), e => e.Code == NotificationTemplateErrors.BodyTooLong);
        Assert.Empty(NotificationTemplateService.Validate(booking, "Booking {{Number}}", "Hi {{FullName}}\n{{ Car }}"));
    }

    [Fact]
    public async Task Save_stores_the_text_and_new_emails_use_it_while_rows_already_written_keep_their_text()
    {
        await using var scope = _core.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<NotificationTemplateService>();
        var outbox = scope.ServiceProvider.GetRequiredService<NotificationOutbox>();
        var values = new Dictionary<string, string> { ["FullName"] = "Mona", ["Number"] = "BK-9" };

        long before;
        await using (var db = await _core.CreateDbContextAsync())
        {
            var row = await outbox.EnqueueEmailAsync(db, NotificationTemplateKeys.BookingExtended, "en", "m@test.local", values);
            await db.SaveChangesAsync();
            before = row.Id;
        }

        var form = (await service.GetAsync(NotificationTemplateKeys.BookingExtended, "en")).Value;
        form.Subject = "  Extended: {{Number}}  ";
        form.Body = "Dear {{FullName}},\r\n\r\nYour booking {{Number}} has a new return time.   ";
        Assert.True((await service.SaveAsync(form)).IsSuccess);

        var saved = (await service.GetAsync(NotificationTemplateKeys.BookingExtended, "en")).Value;
        Assert.Equal("Extended: {{Number}}", saved.Subject);
        Assert.Equal("Dear {{FullName}},\n\nYour booking {{Number}} has a new return time.", saved.Body);
        Assert.Contains((await service.ListAsync()).Value, r => r.Key == NotificationTemplateKeys.BookingExtended && r.EditedEn && !r.EditedAr);

        await using (var db = await _core.CreateDbContextAsync())
        {
            var after = await outbox.EnqueueEmailAsync(db, NotificationTemplateKeys.BookingExtended, "en", "m@test.local", values);
            Assert.Equal("Extended: BK-9", after.Subject);
            Assert.Contains("Your booking BK-9 has a new return time.", after.Body);
            Assert.DoesNotContain("has a new return time", (await db.Notifications.SingleAsync(n => n.Id == before)).Body);
        }

        // Restore default: the form gets the shipped text, saving it clears the Edited flag.
        var restored = service.GetDefault(NotificationTemplateKeys.BookingExtended, "en").Value;
        saved.Subject = restored.Subject;
        saved.Body = restored.Body;
        Assert.True((await service.SaveAsync(saved)).IsSuccess);
        Assert.Contains((await service.ListAsync()).Value, r => r.Key == NotificationTemplateKeys.BookingExtended && !r.EditedEn);
    }

    [Fact]
    public async Task Save_refuses_invalid_text_and_a_template_changed_since_it_was_loaded()
    {
        await using var scope = _core.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<NotificationTemplateService>();

        var form = (await service.GetAsync(NotificationTemplateKeys.ConfirmEmail, "ar")).Value;
        var original = form.Body;
        form.Body = "مرحباً {{FullName}}"; // link removed
        Assert.Contains((await service.SaveAsync(form)).Errors, e => e.Code == NotificationTemplateErrors.RequiredPlaceholderMissing);

        var stale = (await service.GetAsync(NotificationTemplateKeys.ConfirmEmail, "ar")).Value;
        var fresh = (await service.GetAsync(NotificationTemplateKeys.ConfirmEmail, "ar")).Value;
        fresh.Subject = "تأكيد البريد";
        Assert.True((await service.SaveAsync(fresh)).IsSuccess);

        stale.Subject = "قديم";
        Assert.Equal(CommonErrors.ConcurrencyConflict, (await service.SaveAsync(stale)).Errors.Single().Code);
        Assert.Equal("تأكيد البريد", (await service.GetAsync(NotificationTemplateKeys.ConfirmEmail, "ar")).Value.Subject);
        Assert.Equal(original, (await service.GetAsync(NotificationTemplateKeys.ConfirmEmail, "ar")).Value.Body);

        Assert.Equal(CommonErrors.NotFound, (await service.GetAsync("No.Such.Key", "ar")).Errors.Single().Code);
        Assert.Equal(CommonErrors.NotFound, (await service.GetAsync(NotificationTemplateKeys.ConfirmEmail, "fr")).Errors.Single().Code);
    }

    [Fact]
    public async Task Preview_renders_the_unsaved_text_with_sample_values_inside_the_layout()
    {
        await using var scope = _core.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<NotificationTemplateService>();

        var preview = (await service.PreviewAsync(NotificationTemplateKeys.ResetPassword, "ar", "إعادة {{FullName}}", "<b>{{FullName}}</b>\n{{Link}}")).Value;

        Assert.Equal("إعادة سارة أحمد", preview.Subject);
        Assert.Contains("dir=\"rtl\"", preview.Html);
        Assert.Contains("&lt;b&gt;سارة أحمد&lt;/b&gt;", preview.Html);
        Assert.Contains(">اختيار كلمة مرور جديدة</a>", preview.Html);
        Assert.Equal(NotificationTemplateSeeder.DefaultFor(NotificationTemplateKeys.ResetPassword, "ar")!.Subject,
            (await service.GetAsync(NotificationTemplateKeys.ResetPassword, "ar")).Value.Subject); // nothing saved
    }

    [Theory]
    [InlineData(AppRoles.Operations)]
    [InlineData(AppRoles.Accountant)]
    [InlineData(AppRoles.Reception)]
    [InlineData(AppRoles.Customer)]
    public async Task Only_admin_may_use_the_template_editor(string role)
    {
        await using var scope = _core.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<NotificationTemplateService>();
        var form = (await service.GetAsync(NotificationTemplateKeys.BookingCreated, "en")).Value;

        _core.CurrentUser.SetRoles(role);
        form.Subject = "Hacked";

        Assert.Equal(CommonErrors.Forbidden, (await service.ListAsync()).Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden, (await service.GetAsync(NotificationTemplateKeys.BookingCreated, "en")).Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden, service.GetDefault(NotificationTemplateKeys.BookingCreated, "en").Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden, (await service.PreviewAsync(NotificationTemplateKeys.BookingCreated, "en", "s", "b")).Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden, (await service.SaveAsync(form)).Errors.Single().Code);

        await using var db = await _core.CreateDbContextAsync();
        Assert.NotEqual("Hacked", (await db.NotificationTemplates.SingleAsync(t => t.Key == NotificationTemplateKeys.BookingCreated && t.Language == "en")).Subject);
    }
}
