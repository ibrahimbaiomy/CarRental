using CarRental.Core.Customers;
using CarRental.Core.Notifications;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Data.Seed;

/// <summary>
/// Default ar/en templates for every template key (D33). Inserts missing (key, language) pairs only,
/// so templates edited by the client (Session 8 editor) are never overwritten.
/// </summary>
public class NotificationTemplateSeeder
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;

    public NotificationTemplateSeeder(IDbContextFactory<AppDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public static IReadOnlyList<NotificationTemplate> Defaults { get; } = [.. CoreDefaults(), .. StaffInviteDefaults(), .. BookingTemplates.Defaults(), .. MaintenanceTemplates.Defaults()];

    private static IEnumerable<NotificationTemplate> CoreDefaults() =>
    [
        new()
        {
            Key = NotificationTemplateKeys.ConfirmEmail,
            Language = Languages.Arabic,
            Subject = "تأكيد بريدك الإلكتروني",
            Body = """
                <div dir="rtl" style="font-family:Tahoma,Arial,sans-serif">
                <p>مرحباً {{FullName}}،</p>
                <p>شكراً لتسجيلك. لتفعيل حسابك يرجى تأكيد بريدك الإلكتروني:</p>
                <p><a href="{{Link}}">تأكيد البريد الإلكتروني</a></p>
                <p>إذا لم تقم بإنشاء هذا الحساب فتجاهل هذه الرسالة.</p>
                </div>
                """,
        },
        new()
        {
            Key = NotificationTemplateKeys.ConfirmEmail,
            Language = Languages.English,
            Subject = "Confirm your email",
            Body = """
                <div style="font-family:Arial,sans-serif">
                <p>Hello {{FullName}},</p>
                <p>Thank you for registering. Please confirm your email to activate your account:</p>
                <p><a href="{{Link}}">Confirm email</a></p>
                <p>If you did not create this account, ignore this message.</p>
                </div>
                """,
        },
        new()
        {
            Key = NotificationTemplateKeys.ResetPassword,
            Language = Languages.Arabic,
            Subject = "إعادة تعيين كلمة المرور",
            Body = """
                <div dir="rtl" style="font-family:Tahoma,Arial,sans-serif">
                <p>مرحباً {{FullName}}،</p>
                <p>طلبت إعادة تعيين كلمة المرور. اضغط على الرابط التالي لاختيار كلمة مرور جديدة:</p>
                <p><a href="{{Link}}">إعادة تعيين كلمة المرور</a></p>
                <p>إذا لم تطلب ذلك فتجاهل هذه الرسالة؛ كلمة المرور الحالية لن تتغير.</p>
                </div>
                """,
        },
        new()
        {
            Key = NotificationTemplateKeys.ResetPassword,
            Language = Languages.English,
            Subject = "Reset your password",
            Body = """
                <div style="font-family:Arial,sans-serif">
                <p>Hello {{FullName}},</p>
                <p>You asked to reset your password. Use the link below to choose a new one:</p>
                <p><a href="{{Link}}">Reset password</a></p>
                <p>If you did not ask for this, ignore this message; your password will not change.</p>
                </div>
                """,
        },
    ];

    private static IEnumerable<NotificationTemplate> StaffInviteDefaults() =>
    [
        new()
        {
            Key = NotificationTemplateKeys.StaffInvite,
            Language = Languages.Arabic,
            Subject = "دعوة لإنشاء كلمة المرور لحسابك",
            Body = """
                <div dir="rtl" style="font-family:Tahoma,Arial,sans-serif">
                <p>مرحباً {{FullName}}،</p>
                <p>تم إنشاء حساب لك في نظام تأجير السيارات. لتفعيله اختر كلمة مرور من الرابط التالي:</p>
                <p><a href="{{Link}}">اختيار كلمة المرور</a></p>
                <p>الرابط صالح لمدة يوم واحد. إذا انتهت صلاحيته اطلب من مدير النظام إرسال دعوة جديدة.</p>
                </div>
                """,
        },
        new()
        {
            Key = NotificationTemplateKeys.StaffInvite,
            Language = Languages.English,
            Subject = "Set the password for your account",
            Body = """
                <div style="font-family:Arial,sans-serif">
                <p>Hello {{FullName}},</p>
                <p>An account was created for you in the car rental system. To activate it, choose a password:</p>
                <p><a href="{{Link}}">Choose password</a></p>
                <p>The link is valid for one day. If it expires, ask the administrator to send a new invitation.</p>
                </div>
                """,
        },
    ];

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);

        var existing = await db.NotificationTemplates
            .Select(t => new { t.Key, t.Language })
            .ToListAsync(cancellationToken);

        foreach (var template in Defaults)
        {
            if (!existing.Any(e => e.Key == template.Key && e.Language == template.Language))
            {
                db.NotificationTemplates.Add(new NotificationTemplate
                {
                    Key = template.Key,
                    Language = template.Language,
                    Subject = template.Subject,
                    Body = template.Body,
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
