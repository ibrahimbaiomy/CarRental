using CarRental.Core.Customers;

namespace CarRental.Core.Notifications;

/// <summary>Who receives a template (shown in the editor).</summary>
public enum TemplateAudience
{
    /// <summary>The user of an account email (confirmation, reset, invitation).</summary>
    AccountUser,
    Renter,
    Operations,
}

/// <summary>What a template key accepts (D57): its placeholders, the required ones, the button label and sample values.</summary>
public sealed record NotificationTemplateInfo(
    string Key,
    TemplateAudience Audience,
    IReadOnlyList<string> Placeholders,
    IReadOnlyList<string> Required,
    string LinkLabelAr,
    string LinkLabelEn)
{
    public string LinkLabel(string language) => language == Languages.English ? LinkLabelEn : LinkLabelAr;
}

/// <summary>
/// One entry per template key. The editor accepts only these placeholders; required ones (the account link) must
/// stay in the body. The services that write the outbox rows supply exactly these values.
/// </summary>
public static class NotificationTemplateCatalog
{
    private static readonly string[] AccountPlaceholders = ["FullName", EmailRenderer.LinkPlaceholder];

    /// <summary>Values supplied by <c>BookingNotifications</c> for every booking email.</summary>
    public static readonly IReadOnlyList<string> BookingPlaceholders =
        ["FullName", "Customer", "Phone", "Number", "Car", "Pickup", "Return", "Total", "Fee", "Amount", "Deadline", "Delivery", "Collection"];

    /// <summary>Booking emails to operations also carry {{Link}}: the staff bookings page.</summary>
    private static readonly string[] OperationsBookingPlaceholders = [.. BookingPlaceholders, EmailRenderer.LinkPlaceholder];

    private static readonly string[] MaintenancePlaceholders = ["Car", "Start", "End", "Bookings", EmailRenderer.LinkPlaceholder];

    /// <summary>Values supplied by <c>IncidentService</c>; {{Number}} is the linked booking (or "-"), {{Link}} the incidents page.</summary>
    private static readonly string[] IncidentPlaceholders =
        ["IncidentNumber", "Car", "Occurred", "Severity", "Location", "Number", "Description", "ReportedBy", EmailRenderer.LinkPlaceholder];

    private static readonly Dictionary<string, NotificationTemplateInfo> Entries = new NotificationTemplateInfo[]
    {
        Account(NotificationTemplateKeys.ConfirmEmail, "تأكيد البريد الإلكتروني", "Confirm email"),
        Account(NotificationTemplateKeys.ResetPassword, "اختيار كلمة مرور جديدة", "Choose a new password"),
        Account(NotificationTemplateKeys.StaffInvite, "اختيار كلمة المرور", "Choose password"),
        Booking(NotificationTemplateKeys.BookingCreated, TemplateAudience.Operations),
        Booking(NotificationTemplateKeys.BookingConfirmed, TemplateAudience.Renter),
        Booking(NotificationTemplateKeys.BookingCancelled, TemplateAudience.Renter),
        Booking(NotificationTemplateKeys.BookingExpired, TemplateAudience.Renter),
        Booking(NotificationTemplateKeys.BookingPaidAwaitingConfirmation, TemplateAudience.Operations),
        Booking(NotificationTemplateKeys.BookingExtended, TemplateAudience.Renter),
        Booking(NotificationTemplateKeys.BookingReassigned, TemplateAudience.Renter),
        Booking(NotificationTemplateKeys.BookingPaymentReminder, TemplateAudience.Renter),
        Booking(NotificationTemplateKeys.BookingReturnReminder, TemplateAudience.Renter),
        Booking(NotificationTemplateKeys.BookingOverdue, TemplateAudience.Operations),
        Booking(NotificationTemplateKeys.PaymentReceived, TemplateAudience.Renter),
        Booking(NotificationTemplateKeys.PaymentNeedsRefund, TemplateAudience.Operations),
        new(NotificationTemplateKeys.MaintenanceOverlapsBookings, TemplateAudience.Operations, MaintenancePlaceholders, [], "فتح الصيانة", "Open maintenance"),
        new(NotificationTemplateKeys.IncidentCreated, TemplateAudience.Operations, IncidentPlaceholders, [], "فتح الحوادث", "Open incidents"),
    }.ToDictionary(e => e.Key, StringComparer.Ordinal);

    public static IReadOnlyCollection<NotificationTemplateInfo> All => Entries.Values;

    public static NotificationTemplateInfo? Find(string key) => Entries.GetValueOrDefault(key);

    /// <summary>Example values for the editor preview, in the template's language.</summary>
    public static IReadOnlyDictionary<string, string> SampleValues(string language)
    {
        var en = language == Languages.English;
        return new Dictionary<string, string>
        {
            ["FullName"] = en ? "Sara Ahmed" : "سارة أحمد",
            ["Customer"] = en ? "Sara Ahmed" : "سارة أحمد",
            ["Phone"] = "01001234567",
            ["Number"] = "BK-2026-000123",
            ["Car"] = en ? "Toyota Corolla (ABC 123)" : "Toyota Corolla (أ ب ج 123)",
            ["Pickup"] = en ? "Thursday 3 December 2026 10:00" : "الخميس 3 ديسمبر 2026 10:00",
            ["Return"] = en ? "Saturday 5 December 2026 10:00" : "السبت 5 ديسمبر 2026 10:00",
            ["Total"] = en ? "2,280.00 EGP" : "2,280.00 ج.م",
            ["Fee"] = en ? "228.00 EGP" : "228.00 ج.م",
            ["Amount"] = en ? "684.00 EGP" : "684.00 ج.م",
            ["Deadline"] = en ? "Tuesday 1 December 2026 18:00" : "الثلاثاء 1 ديسمبر 2026 18:00",
            ["Delivery"] = en ? "Delivery to: 12 Abbas El Akkad St, Nasr City" : "التوصيل إلى: 12 شارع عباس العقاد، مدينة نصر",
            ["Collection"] = en ? "Collection from: 12 Abbas El Akkad St, Nasr City" : "الاستلام من: 12 شارع عباس العقاد، مدينة نصر",
            ["Start"] = en ? "Thursday 3 December 2026 09:00" : "الخميس 3 ديسمبر 2026 09:00",
            ["End"] = en ? "Friday 4 December 2026 17:00" : "الجمعة 4 ديسمبر 2026 17:00",
            ["Bookings"] = "BK-2026-000123, BK-2026-000124",
            ["IncidentNumber"] = "INC-2026-000045",
            ["Occurred"] = en ? "Friday 4 December 2026 15:30" : "الجمعة 4 ديسمبر 2026 15:30",
            ["Severity"] = en ? "High" : "عالية",
            ["Location"] = en ? "Ring Road, Nasr City" : "الطريق الدائري، مدينة نصر",
            ["Description"] = en ? "Rear bumper hit while parking." : "اصطدام بالصدام الخلفي أثناء الركن.",
            ["ReportedBy"] = en ? "Mona Ali" : "منى علي",
            [EmailRenderer.LinkPlaceholder] = "https://example.com/Account/Link",
        };
    }

    private static NotificationTemplateInfo Account(string key, string labelAr, string labelEn) =>
        new(key, TemplateAudience.AccountUser, AccountPlaceholders, [EmailRenderer.LinkPlaceholder], labelAr, labelEn);

    private static NotificationTemplateInfo Booking(string key, TemplateAudience audience) =>
        audience == TemplateAudience.Operations
            ? new(key, audience, OperationsBookingPlaceholders, [], "فتح الحجوزات", "Open bookings")
            : new(key, audience, BookingPlaceholders, [], "فتح", "Open");
}
