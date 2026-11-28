namespace CarRental.Core.Notifications;

/// <summary>Template keys. Each key has default ar/en templates in <c>NotificationTemplateSeeder</c> (D33).</summary>
public static class NotificationTemplateKeys
{
    public const string ConfirmEmail = "Account.ConfirmEmail";
    public const string ResetPassword = "Account.ResetPassword";
    public const string StaffInvite = "Account.StaffInvite";

    public const string BookingCreated = "Booking.Created";
    public const string BookingConfirmed = "Booking.Confirmed";
    public const string BookingCancelled = "Booking.Cancelled";
    public const string BookingExpired = "Booking.Expired";
    public const string BookingPaidAwaitingConfirmation = "Booking.PaidAwaitingConfirmation";
    public const string BookingExtended = "Booking.Extended";
    public const string BookingReassigned = "Booking.Reassigned";
    public const string BookingPaymentReminder = "Booking.PaymentReminder";
    public const string BookingReturnReminder = "Booking.ReturnReminder";
    public const string BookingOverdue = "Booking.Overdue";

    public const string PaymentReceived = "Payment.Received";
    public const string PaymentNeedsRefund = "Payment.NeedsRefund";

    public const string MaintenanceOverlapsBookings = "Maintenance.OverlapsBookings";

    public const string IncidentCreated = "Incident.Created";

    /// <summary>Every key above, in declaration order.</summary>
    public static IReadOnlyList<string> All { get; } = typeof(NotificationTemplateKeys)
        .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string))
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToList();
}
