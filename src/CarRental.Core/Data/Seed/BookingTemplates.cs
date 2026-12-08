using CarRental.Core.Notifications;
using static CarRental.Core.Data.Seed.NotificationTemplateSeeder;

namespace CarRental.Core.Data.Seed;

/// <summary>
/// Default ar/en templates for booking and payment events (D33, D57; Instructions §7), plain text, one paragraph
/// per line. Placeholders: see <see cref="NotificationTemplateCatalog.BookingPlaceholders"/> (dates in company-local time).
/// </summary>
internal static class BookingTemplates
{
    public static IEnumerable<NotificationTemplate> Defaults() =>
    [
        Ar(NotificationTemplateKeys.BookingCreated, "طلب حجز جديد {{Number}}", """
            طلب حجز جديد {{Number}}.
            العميل: {{Customer}} — {{Phone}}
            السيارة: {{Car}}
            من {{Pickup}} إلى {{Return}}
            {{Delivery}}
            {{Collection}}
            الإجمالي: {{Total}}
            {{Link}}
            """),
        En(NotificationTemplateKeys.BookingCreated, "New booking request {{Number}}", """
            New booking request {{Number}}.
            Customer: {{Customer}} — {{Phone}}
            Car: {{Car}}
            From {{Pickup}} to {{Return}}
            {{Delivery}}
            {{Collection}}
            Total: {{Total}}
            {{Link}}
            """),

        Ar(NotificationTemplateKeys.BookingConfirmed, "تم تأكيد حجزك {{Number}}", """
            مرحباً {{FullName}}،
            تم تأكيد حجزك {{Number}}.
            السيارة: {{Car}}
            الاستلام: {{Pickup}}
            الإرجاع: {{Return}}
            {{Delivery}}
            {{Collection}}
            الإجمالي: {{Total}}
            يُرجى إحضار الرخصة والهوية الأصلية عند الاستلام.
            """),
        En(NotificationTemplateKeys.BookingConfirmed, "Your booking {{Number}} is confirmed", """
            Hello {{FullName}},
            Your booking {{Number}} is confirmed.
            Car: {{Car}}
            Pickup: {{Pickup}}
            Return: {{Return}}
            {{Delivery}}
            {{Collection}}
            Total: {{Total}}
            Please bring your original license and ID at pickup.
            """),

        Ar(NotificationTemplateKeys.BookingCancelled, "تم إلغاء حجزك {{Number}}", """
            مرحباً {{FullName}}،
            تم إلغاء حجزك {{Number}} ({{Car}}، من {{Pickup}}).
            رسوم الإلغاء: {{Fee}}
            """),
        En(NotificationTemplateKeys.BookingCancelled, "Your booking {{Number}} is cancelled", """
            Hello {{FullName}},
            Your booking {{Number}} ({{Car}}, from {{Pickup}}) has been cancelled.
            Cancellation fee: {{Fee}}
            """),

        Ar(NotificationTemplateKeys.BookingExpired, "انتهت صلاحية حجزك {{Number}}", """
            مرحباً {{FullName}}،
            انتهت صلاحية حجزك {{Number}} ({{Car}}، من {{Pickup}}) لعدم إتمام الدفع في الموعد. لا توجد رسوم.
            يمكنك حجز السيارة من جديد إن كانت متاحة.
            """),
        En(NotificationTemplateKeys.BookingExpired, "Your booking {{Number}} has expired", """
            Hello {{FullName}},
            Your booking {{Number}} ({{Car}}, from {{Pickup}}) has expired because the payment was not completed in time. There is no fee.
            You can book again if the car is still available.
            """),

        Ar(NotificationTemplateKeys.BookingPaidAwaitingConfirmation, "حجز مدفوع ينتظر التأكيد {{Number}}", """
            تم استلام الدفع للحجز {{Number}} وهو ينتظر التأكيد.
            العميل: {{Customer}} — {{Phone}}
            السيارة: {{Car}}، من {{Pickup}} إلى {{Return}}
            {{Link}}
            """),
        En(NotificationTemplateKeys.BookingPaidAwaitingConfirmation, "Paid booking awaiting confirmation {{Number}}", """
            The payment for booking {{Number}} was received and the booking is waiting for confirmation.
            Customer: {{Customer}} — {{Phone}}
            Car: {{Car}}, from {{Pickup}} to {{Return}}
            {{Link}}
            """),

        Ar(NotificationTemplateKeys.BookingExtended, "تم تمديد حجزك {{Number}}", """
            مرحباً {{FullName}}،
            تم تمديد حجزك {{Number}} ({{Car}}).
            موعد الإرجاع الجديد: {{Return}}
            الإجمالي الجديد: {{Total}}
            """),
        En(NotificationTemplateKeys.BookingExtended, "Your booking {{Number}} was extended", """
            Hello {{FullName}},
            Your booking {{Number}} ({{Car}}) was extended.
            New return: {{Return}}
            New total: {{Total}}
            """),

        Ar(NotificationTemplateKeys.BookingReassigned, "تغيير السيارة في حجزك {{Number}}", """
            مرحباً {{FullName}}،
            تم تغيير السيارة في حجزك {{Number}}.
            السيارة الجديدة: {{Car}}
            الاستلام: {{Pickup}}
            الإرجاع: {{Return}}
            الإجمالي: {{Total}}
            """),
        En(NotificationTemplateKeys.BookingReassigned, "A different car for your booking {{Number}}", """
            Hello {{FullName}},
            The car for your booking {{Number}} has changed.
            New car: {{Car}}
            Pickup: {{Pickup}}
            Return: {{Return}}
            Total: {{Total}}
            """),

        Ar(NotificationTemplateKeys.BookingPaymentReminder, "تذكير بالدفع للحجز {{Number}}", """
            مرحباً {{FullName}}،
            نذكّرك بإتمام دفع المبلغ المطلوب لحجزك {{Number}} ({{Car}}) قبل {{Deadline}}.
            يمكنك الدفع من صفحة «حجوزاتي» أو لدى الشركة. إذا لم يتم الدفع في الموعد ينتهي الحجز تلقائياً.
            الاستلام: {{Pickup}}
            الإجمالي: {{Total}}
            """),
        En(NotificationTemplateKeys.BookingPaymentReminder, "Payment reminder for booking {{Number}}", """
            Hello {{FullName}},
            This is a reminder to pay the required amount for your booking {{Number}} ({{Car}}) before {{Deadline}}.
            You can pay from "My bookings" or at the company. If it is not paid in time, the booking expires.
            Pickup: {{Pickup}}
            Total: {{Total}}
            """),

        Ar(NotificationTemplateKeys.BookingReturnReminder, "تذكير بموعد إرجاع السيارة — {{Number}}", """
            مرحباً {{FullName}}،
            نذكّرك بأن موعد إرجاع السيارة {{Car}} للحجز {{Number}} هو {{Return}}.
            إذا احتجت إلى تمديد الحجز يُرجى التواصل مع الشركة قبل الموعد.
            """),
        En(NotificationTemplateKeys.BookingReturnReminder, "Return reminder for booking {{Number}}", """
            Hello {{FullName}},
            A reminder that the car {{Car}} of booking {{Number}} is due back on {{Return}}.
            If you need more time, please contact the company before then to extend the booking.
            """),

        Ar(NotificationTemplateKeys.BookingOverdue, "تأخر إرجاع سيارة — {{Number}}", """
            لم تُرجع السيارة {{Car}} للحجز {{Number}} في موعدها {{Return}}.
            العميل: {{Customer}} — {{Phone}}
            يُرجى التواصل مع العميل والتحقق من الحجوزات التالية لهذه السيارة.
            {{Link}}
            """),
        En(NotificationTemplateKeys.BookingOverdue, "Overdue return — {{Number}}", """
            The car {{Car}} of booking {{Number}} was not returned at {{Return}}.
            Customer: {{Customer}} — {{Phone}}
            Please contact the customer and check the next bookings of this car.
            {{Link}}
            """),

        Ar(NotificationTemplateKeys.PaymentReceived, "تم استلام دفعتك للحجز {{Number}}", """
            مرحباً {{FullName}}،
            استلمنا دفعتك بقيمة {{Amount}} للحجز {{Number}} ({{Car}}).
            الاستلام: {{Pickup}}
            إجمالي الحجز: {{Total}}
            شكراً لك.
            """),
        En(NotificationTemplateKeys.PaymentReceived, "Payment received for booking {{Number}}", """
            Hello {{FullName}},
            We received your payment of {{Amount}} for booking {{Number}} ({{Car}}).
            Pickup: {{Pickup}}
            Booking total: {{Total}}
            Thank you.
            """),

        Ar(NotificationTemplateKeys.PaymentNeedsRefund, "دفعة إلكترونية تحتاج إلى استرداد — {{Number}}", """
            وصلت دفعة إلكترونية بقيمة {{Amount}} للحجز {{Number}} ولم يمكن قبولها تلقائياً (متأخرة والسيارة أو الموعد لم يعودا متاحين، أو مبلغ مختلف، أو الحجز مدفوع أو ملغي).
            العميل: {{Customer}} — {{Phone}}
            السيارة: {{Car}}، من {{Pickup}} إلى {{Return}}
            يُرجى رد المبلغ من لوحة بوابة الدفع ثم تسجيل الاسترداد (إلكتروني) في الحجز، أو تأكيد الحجز يدوياً إن أمكن.
            {{Link}}
            """),
        En(NotificationTemplateKeys.PaymentNeedsRefund, "Online payment to refund — {{Number}}", """
            An online payment of {{Amount}} for booking {{Number}} arrived and could not be accepted automatically (late and the car or time is no longer available, a different amount, or the booking is already paid or cancelled).
            Customer: {{Customer}} — {{Phone}}
            Car: {{Car}}, from {{Pickup}} to {{Return}}
            Please refund it in the payment gateway dashboard, then record the refund (Online) on the booking, or confirm the booking by hand if that is still possible.
            {{Link}}
            """),
    ];
}
