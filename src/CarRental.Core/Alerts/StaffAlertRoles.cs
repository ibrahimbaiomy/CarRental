using CarRental.Core.Users;

namespace CarRental.Core.Alerts;

/// <summary>Who gets each alert (D72, Instructions §5): the active staff users in these roles when it is written.</summary>
public static class StaffAlertRoles
{
    public static IReadOnlyList<string> For(StaffAlertKind kind) => kind switch
    {
        StaffAlertKind.BookingCreated or StaffAlertKind.BookingPaidAwaitingConfirmation or StaffAlertKind.BookingOverdue =>
            [AppRoles.Admin, AppRoles.Operations, AppRoles.Reception],
        StaffAlertKind.PaymentNeedsRefund => [AppRoles.Admin, AppRoles.Accountant],
        StaffAlertKind.MaintenanceOverlapsBookings or StaffAlertKind.IncidentCreated => [AppRoles.Admin, AppRoles.Operations],
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
