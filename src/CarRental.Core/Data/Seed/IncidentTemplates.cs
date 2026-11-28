using CarRental.Core.Notifications;
using static CarRental.Core.Data.Seed.NotificationTemplateSeeder;

namespace CarRental.Core.Data.Seed;

/// <summary>
/// Default ar/en template for a new incident, to operations (D33, D57, D59). Placeholders: {{IncidentNumber}},
/// {{Car}}, {{Occurred}} (company-local time), {{Severity}}, {{Location}}, {{Number}} (the linked booking),
/// {{Description}}, {{ReportedBy}}, {{Link}} (the incidents page). Empty values are "-".
/// </summary>
internal static class IncidentTemplates
{
    public static IEnumerable<NotificationTemplate> Defaults() =>
    [
        Ar(NotificationTemplateKeys.IncidentCreated, "حادث جديد {{IncidentNumber}}: {{Car}}", """
            تم تسجيل حادث جديد للسيارة {{Car}}.
            رقم الحادث: {{IncidentNumber}}
            وقت الحادث: {{Occurred}}
            الخطورة: {{Severity}}
            المكان: {{Location}}
            الحجز: {{Number}}
            الوصف: {{Description}}
            سجّله: {{ReportedBy}}
            {{Link}}
            """),
        En(NotificationTemplateKeys.IncidentCreated, "New incident {{IncidentNumber}}: {{Car}}", """
            A new incident was recorded for {{Car}}.
            Incident number: {{IncidentNumber}}
            Occurred at: {{Occurred}}
            Severity: {{Severity}}
            Location: {{Location}}
            Booking: {{Number}}
            Description: {{Description}}
            Reported by: {{ReportedBy}}
            {{Link}}
            """),
    ];
}
