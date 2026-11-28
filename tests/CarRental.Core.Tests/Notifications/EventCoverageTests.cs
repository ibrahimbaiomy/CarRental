using CarRental.Core.Data.Seed;
using CarRental.Core.Notifications;

namespace CarRental.Core.Tests.Notifications;

/// <summary>
/// Every event of Instructions §7 has a template key with ar/en defaults and a catalog entry (D33). That each key is
/// actually written is covered by the feature tests that assert its outbox row (named next to each event).
/// </summary>
public class EventCoverageTests
{
    /// <summary>Instructions §7 event → template key (feature test that asserts the row).</summary>
    public static readonly TheoryData<string, string> Events = new()
    {
        { "new booking (to operations)", NotificationTemplateKeys.BookingCreated },                         // BookingLifecycleTests
        { "booking confirmed (to renter)", NotificationTemplateKeys.BookingConfirmed },                     // BookingLifecycleTests, PaymentWebhookTests
        { "booking cancelled (to renter)", NotificationTemplateKeys.BookingCancelled },                     // BookingLifecycleTests
        { "booking expired (to renter)", NotificationTemplateKeys.BookingExpired },                         // BookingLifecycleTests
        { "booking extended (to renter)", NotificationTemplateKeys.BookingExtended },                       // BookingChangeTests
        { "booking moved to another car (to renter)", NotificationTemplateKeys.BookingReassigned },         // BookingChangeTests
        { "paid booking awaiting confirmation (to operations)", NotificationTemplateKeys.BookingPaidAwaitingConfirmation }, // BookingLifecycleTests, PaymentWebhookTests
        { "payment after expiry that needs a refund (to operations)", NotificationTemplateKeys.PaymentNeedsRefund }, // LatePaymentTests
        { "payment received (to renter)", NotificationTemplateKeys.PaymentReceived },                       // BillingServiceTests, PaymentWebhookTests
        { "payment-deadline reminder (to renter)", NotificationTemplateKeys.BookingPaymentReminder },       // BookingReminderTests
        { "return reminder, 1 day before (to renter)", NotificationTemplateKeys.BookingReturnReminder },     // BookingReminderTests
        { "overdue return (to operations)", NotificationTemplateKeys.BookingOverdue },                      // BookingReminderTests
        { "maintenance overlapping held bookings (to operations)", NotificationTemplateKeys.MaintenanceOverlapsBookings }, // MaintenanceTests
        { "incident created (to operations)", NotificationTemplateKeys.IncidentCreated },                   // IncidentTests
        { "email confirmation", NotificationTemplateKeys.ConfirmEmail },                                    // CustomerRegistrationTests
        { "password reset", NotificationTemplateKeys.ResetPassword },                                       // account tests
        { "staff invitation", NotificationTemplateKeys.StaffInvite },                                       // UserManagementTests
    };

    [Theory]
    [MemberData(nameof(Events))]
    public void Event_has_a_key_defaults_and_a_catalog_entry(string evt, string key)
    {
        Assert.True(NotificationTemplateKeys.All.Contains(key), evt);
        Assert.NotNull(NotificationTemplateCatalog.Find(key));
        Assert.NotNull(NotificationTemplateSeeder.DefaultFor(key, "ar"));
        Assert.NotNull(NotificationTemplateSeeder.DefaultFor(key, "en"));
    }

    [Fact]
    public void Every_operations_email_has_an_open_button_to_its_staff_list()
    {
        var operations = NotificationTemplateCatalog.All.Where(e => e.Audience == TemplateAudience.Operations).ToList();
        Assert.Equal(6, operations.Count);
        Assert.All(operations, entry =>
        {
            Assert.Contains(EmailRenderer.LinkPlaceholder, entry.Placeholders);
            Assert.Contains("{{Link}}", NotificationTemplateSeeder.DefaultFor(entry.Key, "ar")!.Body);
            Assert.Contains("{{Link}}", NotificationTemplateSeeder.DefaultFor(entry.Key, "en")!.Body);
        });

        // Format 3 upgrades exactly the operations emails that gained the button (the incident email had it from the start).
        Assert.Equal(
            operations.Select(e => e.Key).Where(k => k != NotificationTemplateKeys.IncidentCreated).Order(),
            NotificationTemplateSeeder.LinkAddedKeys.Order());
    }

    [Fact]
    public void Every_key_belongs_to_an_event()
    {
        var mapped = Events.Select(row => (string)row[1]).ToHashSet();
        Assert.All(NotificationTemplateKeys.All, key => Assert.Contains(key, mapped));
    }
}
