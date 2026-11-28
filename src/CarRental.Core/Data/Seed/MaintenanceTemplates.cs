using CarRental.Core.Notifications;
using static CarRental.Core.Data.Seed.NotificationTemplateSeeder;

namespace CarRental.Core.Data.Seed;

/// <summary>
/// Default ar/en templates for maintenance events (D33, D57). Placeholders: {{Car}}, {{Start}}, {{End}}
/// (company-local time, or "open"), {{Bookings}} (comma-separated booking numbers), {{Link}} (the maintenance page).
/// </summary>
internal static class MaintenanceTemplates
{
    public static IEnumerable<NotificationTemplate> Defaults() =>
    [
        Ar(NotificationTemplateKeys.MaintenanceOverlapsBookings, "صيانة تتعارض مع حجوزات: {{Car}}", """
            تم تسجيل صيانة للسيارة {{Car}} تتعارض مع حجوزات قائمة.
            من {{Start}} إلى {{End}}
            الحجوزات المتأثرة: {{Bookings}}
            يُرجى نقل هذه الحجوزات إلى سيارة أخرى أو التواصل مع العملاء.
            {{Link}}
            """),
        En(NotificationTemplateKeys.MaintenanceOverlapsBookings, "Maintenance overlaps bookings: {{Car}}", """
            Maintenance was recorded for {{Car}} that overlaps existing bookings.
            From {{Start}} to {{End}}
            Affected bookings: {{Bookings}}
            Please move these bookings to another car or contact the customers.
            {{Link}}
            """),
    ];
}
