using CarRental.Core.Customers;
using CarRental.Core.Notifications;

namespace CarRental.Core.Data.Seed;

/// <summary>
/// Default ar/en templates for booking events (D33; Instructions §7). Placeholders: {{FullName}},
/// {{Number}}, {{Car}}, {{Pickup}}, {{Return}} (company-local time), {{Total}}, {{Fee}}, {{Customer}},
/// {{Phone}}, {{Amount}}.
/// </summary>
internal static class BookingTemplates
{
    public static IEnumerable<NotificationTemplate> Defaults() =>
    [
        Ar(NotificationTemplateKeys.BookingCreated, "طلب حجز جديد {{Number}}",
            "<p>طلب حجز جديد <b>{{Number}}</b>.</p><p>العميل: {{Customer}} — {{Phone}}</p><p>السيارة: {{Car}}</p><p>من {{Pickup}} إلى {{Return}}</p><p>الإجمالي: {{Total}}</p>"),
        En(NotificationTemplateKeys.BookingCreated, "New booking request {{Number}}",
            "<p>New booking request <b>{{Number}}</b>.</p><p>Customer: {{Customer}} — {{Phone}}</p><p>Car: {{Car}}</p><p>From {{Pickup}} to {{Return}}</p><p>Total: {{Total}}</p>"),

        Ar(NotificationTemplateKeys.BookingConfirmed, "تم تأكيد حجزك {{Number}}",
            "<p>مرحباً {{FullName}}،</p><p>تم تأكيد حجزك <b>{{Number}}</b>.</p><p>السيارة: {{Car}}</p><p>الاستلام: {{Pickup}}<br/>الإرجاع: {{Return}}</p><p>الإجمالي: {{Total}}</p><p>يُرجى إحضار الرخصة والهوية الأصلية عند الاستلام.</p>"),
        En(NotificationTemplateKeys.BookingConfirmed, "Your booking {{Number}} is confirmed",
            "<p>Hello {{FullName}},</p><p>Your booking <b>{{Number}}</b> is confirmed.</p><p>Car: {{Car}}</p><p>Pickup: {{Pickup}}<br/>Return: {{Return}}</p><p>Total: {{Total}}</p><p>Please bring your original license and ID at pickup.</p>"),

        Ar(NotificationTemplateKeys.BookingCancelled, "تم إلغاء حجزك {{Number}}",
            "<p>مرحباً {{FullName}}،</p><p>تم إلغاء حجزك <b>{{Number}}</b> ({{Car}}، من {{Pickup}}).</p><p>رسوم الإلغاء: {{Fee}}</p>"),
        En(NotificationTemplateKeys.BookingCancelled, "Your booking {{Number}} is cancelled",
            "<p>Hello {{FullName}},</p><p>Your booking <b>{{Number}}</b> ({{Car}}, from {{Pickup}}) has been cancelled.</p><p>Cancellation fee: {{Fee}}</p>"),

        Ar(NotificationTemplateKeys.BookingExpired, "انتهت صلاحية حجزك {{Number}}",
            "<p>مرحباً {{FullName}}،</p><p>انتهت صلاحية حجزك <b>{{Number}}</b> ({{Car}}، من {{Pickup}}) لعدم إتمام الدفع في الموعد. لا توجد رسوم.</p><p>يمكنك حجز السيارة من جديد إن كانت متاحة.</p>"),
        En(NotificationTemplateKeys.BookingExpired, "Your booking {{Number}} has expired",
            "<p>Hello {{FullName}},</p><p>Your booking <b>{{Number}}</b> ({{Car}}, from {{Pickup}}) has expired because the payment was not completed in time. There is no fee.</p><p>You can book again if the car is still available.</p>"),

        Ar(NotificationTemplateKeys.BookingPaidAwaitingConfirmation, "حجز مدفوع ينتظر التأكيد {{Number}}",
            "<p>تم استلام الدفع للحجز <b>{{Number}}</b> وهو ينتظر التأكيد.</p><p>العميل: {{Customer}} — {{Phone}}</p><p>السيارة: {{Car}}، من {{Pickup}} إلى {{Return}}</p>"),
        En(NotificationTemplateKeys.BookingPaidAwaitingConfirmation, "Paid booking awaiting confirmation {{Number}}",
            "<p>The payment for booking <b>{{Number}}</b> was received and the booking is waiting for confirmation.</p><p>Customer: {{Customer}} — {{Phone}}</p><p>Car: {{Car}}, from {{Pickup}} to {{Return}}</p>"),

        Ar(NotificationTemplateKeys.BookingExtended, "تم تمديد حجزك {{Number}}",
            "<p>مرحباً {{FullName}}،</p><p>تم تمديد حجزك <b>{{Number}}</b> ({{Car}}).</p><p>موعد الإرجاع الجديد: {{Return}}</p><p>الإجمالي الجديد: {{Total}}</p>"),
        En(NotificationTemplateKeys.BookingExtended, "Your booking {{Number}} was extended",
            "<p>Hello {{FullName}},</p><p>Your booking <b>{{Number}}</b> ({{Car}}) was extended.</p><p>New return: {{Return}}</p><p>New total: {{Total}}</p>"),

        Ar(NotificationTemplateKeys.BookingReassigned, "تغيير السيارة في حجزك {{Number}}",
            "<p>مرحباً {{FullName}}،</p><p>تم تغيير السيارة في حجزك <b>{{Number}}</b>.</p><p>السيارة الجديدة: {{Car}}</p><p>الاستلام: {{Pickup}}<br/>الإرجاع: {{Return}}</p><p>الإجمالي: {{Total}}</p>"),
        En(NotificationTemplateKeys.BookingReassigned, "A different car for your booking {{Number}}",
            "<p>Hello {{FullName}},</p><p>The car for your booking <b>{{Number}}</b> has changed.</p><p>New car: {{Car}}</p><p>Pickup: {{Pickup}}<br/>Return: {{Return}}</p><p>Total: {{Total}}</p>"),

        Ar(NotificationTemplateKeys.PaymentNeedsRefund, "دفعة إلكترونية تحتاج إلى استرداد — {{Number}}",
            "<p>وصلت دفعة إلكترونية بقيمة <b>{{Amount}}</b> للحجز <b>{{Number}}</b> ولم يمكن قبولها تلقائياً (متأخرة والسيارة أو الموعد لم يعودا متاحين، أو مبلغ مختلف، أو الحجز مدفوع أو ملغي).</p><p>العميل: {{Customer}} — {{Phone}}</p><p>السيارة: {{Car}}، من {{Pickup}} إلى {{Return}}</p><p>يُرجى رد المبلغ من لوحة بوابة الدفع ثم تسجيل الاسترداد (إلكتروني) في الحجز، أو تأكيد الحجز يدوياً إن أمكن.</p>"),
        En(NotificationTemplateKeys.PaymentNeedsRefund, "Online payment to refund — {{Number}}",
            "<p>An online payment of <b>{{Amount}}</b> for booking <b>{{Number}}</b> arrived and could not be accepted automatically (late and the car or time is no longer available, a different amount, or the booking is already paid or cancelled).</p><p>Customer: {{Customer}} — {{Phone}}</p><p>Car: {{Car}}, from {{Pickup}} to {{Return}}</p><p>Please refund it in the payment gateway dashboard, then record the refund (Online) on the booking, or confirm the booking by hand if that is still possible.</p>"),
    ];

    private static NotificationTemplate Ar(string key, string subject, string body) => new()
    {
        Key = key,
        Language = Languages.Arabic,
        Subject = subject,
        Body = $"<div dir=\"rtl\" style=\"font-family:Tahoma,Arial,sans-serif\">{body}</div>",
    };

    private static NotificationTemplate En(string key, string subject, string body) => new()
    {
        Key = key,
        Language = Languages.English,
        Subject = subject,
        Body = $"<div style=\"font-family:Arial,sans-serif\">{body}</div>",
    };
}
