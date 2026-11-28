using CarRental.Core.Customers;
using CarRental.Core.Notifications;

namespace CarRental.Core.Data.Seed;

/// <summary>
/// Default ar/en templates for maintenance events (D33). Placeholders: {{Car}}, {{Start}}, {{End}}
/// (company-local time, or "open"), {{Bookings}} (comma-separated booking numbers).
/// </summary>
internal static class MaintenanceTemplates
{
    public static IEnumerable<NotificationTemplate> Defaults() =>
    [
        new()
        {
            Key = NotificationTemplateKeys.MaintenanceOverlapsBookings,
            Language = Languages.Arabic,
            Subject = "صيانة تتعارض مع حجوزات: {{Car}}",
            Body = "<div dir=\"rtl\" style=\"font-family:Tahoma,Arial,sans-serif\"><p>تم تسجيل صيانة للسيارة <b>{{Car}}</b> تتعارض مع حجوزات قائمة.</p><p>من {{Start}} إلى {{End}}</p><p>الحجوزات المتأثرة: <b>{{Bookings}}</b></p><p>يُرجى نقل هذه الحجوزات إلى سيارة أخرى أو التواصل مع العملاء.</p></div>",
        },
        new()
        {
            Key = NotificationTemplateKeys.MaintenanceOverlapsBookings,
            Language = Languages.English,
            Subject = "Maintenance overlaps bookings: {{Car}}",
            Body = "<div style=\"font-family:Arial,sans-serif\"><p>Maintenance was recorded for <b>{{Car}}</b> that overlaps existing bookings.</p><p>From {{Start}} to {{End}}</p><p>Affected bookings: <b>{{Bookings}}</b></p><p>Please move these bookings to another car or contact the customers.</p></div>",
        },
    ];
}
