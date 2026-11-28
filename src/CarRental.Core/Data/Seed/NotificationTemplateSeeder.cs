using CarRental.Core.Customers;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Data.Seed;

/// <summary>
/// Default ar/en templates for every template key (D33, D57): plain text with placeholders, one paragraph per
/// line, <c>{{Link}}</c> on its own line for the button. Runs at every startup: inserts missing (key, language)
/// pairs and keeps edited templates. When <see cref="FormatVersion"/> is newer than the database's
/// (<c>Notifications.TemplateFormat</c>), every stored template is replaced by its default once (the move from
/// HTML templates to plain text; edits are not kept).
/// </summary>
public class NotificationTemplateSeeder
{
    /// <summary>2 = plain-text templates in the fixed layout (D57).</summary>
    public const int FormatVersion = 2;

    private readonly IDbContextFactory<AppDbContext> _contextFactory;

    public NotificationTemplateSeeder(IDbContextFactory<AppDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public static IReadOnlyList<NotificationTemplate> Defaults { get; } =
        [.. AccountDefaults(), .. BookingTemplates.Defaults(), .. MaintenanceTemplates.Defaults(), .. IncidentTemplates.Defaults()];

    /// <summary>The default of one key and language, or null for an unknown pair.</summary>
    public static NotificationTemplate? DefaultFor(string key, string language) =>
        Defaults.SingleOrDefault(t => t.Key == key && t.Language == language);

    private static IEnumerable<NotificationTemplate> AccountDefaults() =>
    [
        Ar(NotificationTemplateKeys.ConfirmEmail, "تأكيد بريدك الإلكتروني", """
            مرحباً {{FullName}}،
            شكراً لتسجيلك. لتفعيل حسابك يرجى تأكيد بريدك الإلكتروني:
            {{Link}}
            إذا لم تقم بإنشاء هذا الحساب فتجاهل هذه الرسالة.
            """),
        En(NotificationTemplateKeys.ConfirmEmail, "Confirm your email", """
            Hello {{FullName}},
            Thank you for registering. Please confirm your email to activate your account:
            {{Link}}
            If you did not create this account, ignore this message.
            """),
        Ar(NotificationTemplateKeys.ResetPassword, "إعادة تعيين كلمة المرور", """
            مرحباً {{FullName}}،
            طلبت إعادة تعيين كلمة المرور. اضغط على الزر التالي لاختيار كلمة مرور جديدة:
            {{Link}}
            إذا لم تطلب ذلك فتجاهل هذه الرسالة وستبقى كلمة المرور كما هي.
            """),
        En(NotificationTemplateKeys.ResetPassword, "Reset your password", """
            Hello {{FullName}},
            You asked to reset your password. Use the button below to choose a new one:
            {{Link}}
            If you did not ask for this, ignore this message and your password stays the same.
            """),
        Ar(NotificationTemplateKeys.StaffInvite, "دعوة لإنشاء كلمة المرور لحسابك", """
            مرحباً {{FullName}}،
            تم إنشاء حساب لك في نظام تأجير السيارات. لتفعيله اختر كلمة مرور:
            {{Link}}
            الرابط صالح لمدة يوم واحد. إذا انتهت صلاحيته اطلب من مدير النظام إرسال دعوة جديدة.
            """),
        En(NotificationTemplateKeys.StaffInvite, "Set the password for your account", """
            Hello {{FullName}},
            An account was created for you in the car rental system. To activate it, choose a password:
            {{Link}}
            The link is valid for one day. If it expires, ask the administrator to send a new invitation.
            """),
    ];

    internal static NotificationTemplate Ar(string key, string subject, string body) =>
        new() { Key = key, Language = Languages.Arabic, Subject = subject, Body = body };

    internal static NotificationTemplate En(string key, string subject, string body) =>
        new() { Key = key, Language = Languages.English, Subject = subject, Body = body };

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);

        var marker = await db.AppSettings.SingleOrDefaultAsync(a => a.Key == AppSettingKeys.TemplateFormat, cancellationToken);
        var replaceAll = !int.TryParse(marker?.Value, out var stored) || stored < FormatVersion;

        var existing = await db.NotificationTemplates.ToListAsync(cancellationToken);
        foreach (var template in Defaults)
        {
            var row = existing.SingleOrDefault(e => e.Key == template.Key && e.Language == template.Language);
            if (row is null)
            {
                db.NotificationTemplates.Add(new NotificationTemplate
                {
                    Key = template.Key,
                    Language = template.Language,
                    Subject = template.Subject,
                    Body = template.Body,
                });
            }
            else if (replaceAll && (row.Subject != template.Subject || row.Body != template.Body))
            {
                row.Subject = template.Subject;
                row.Body = template.Body;
            }
        }

        if (replaceAll)
        {
            if (marker is null)
            {
                db.AppSettings.Add(new AppSetting { Key = AppSettingKeys.TemplateFormat, Value = FormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            }
            else
            {
                marker.Value = FormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
