using CarRental.Core.Alerts;
using CarRental.Core.Common;
using Microsoft.Extensions.Localization;

namespace CarRental.Web.Components.Shared;

/// <summary>
/// The text of a staff alert (D72), written now from resources in the viewer's language, so a language change shows
/// old alerts in the new one. Numbers, plates and amounts are direction-isolated runs (UI guidelines §1.4); plain
/// text (Unicode isolates), so the same string serves the bell, the list and a toast.
/// </summary>
public static class AlertText
{
    public static string For(IStringLocalizer l, StaffAlertDto alert)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(alert);
        var number = Bidi.LtrText(alert.Number ?? "-");
        var customer = Bidi.AutoText(alert.CustomerName ?? "-");
        var car = string.IsNullOrEmpty(alert.Plate)
            ? Bidi.AutoText(alert.CarLabel ?? "-")
            : $"{Bidi.AutoText(alert.CarLabel ?? "-")} ({Bidi.PlateText(alert.Plate)})";
        return alert.Kind switch
        {
            StaffAlertKind.BookingCreated => l["Alert_BookingCreated", number, customer, car],
            StaffAlertKind.BookingPaidAwaitingConfirmation => l["Alert_BookingPaidAwaitingConfirmation", number, customer],
            StaffAlertKind.PaymentNeedsRefund => l["Alert_PaymentNeedsRefund", number, customer,
                Bidi.LtrText($"{MoneyFormat.Number(alert.Amount ?? 0m, false)} {l["Currency_EGP"]}")],
            StaffAlertKind.BookingOverdue => l["Alert_BookingOverdue", number, customer, car],
            StaffAlertKind.MaintenanceOverlapsBookings => l["Alert_MaintenanceOverlapsBookings", car, Bidi.LtrText((alert.Count ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture))],
            StaffAlertKind.IncidentCreated => l["Alert_IncidentCreated", number, car],
            _ => alert.Kind.ToString(),
        };
    }

    /// <summary>"Just now", "5 min ago", "3 h ago", else the company-local date and time (D52).</summary>
    public static string When(IStringLocalizer l, IClock clock, DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(clock);
        var age = clock.UtcNow - createdAt;
        if (age < TimeSpan.FromMinutes(1))
        {
            return l["Alerts_JustNow"];
        }

        if (age < TimeSpan.FromHours(1))
        {
            return l["Alerts_MinutesAgo", (int)age.TotalMinutes];
        }

        return age < TimeSpan.FromHours(24)
            ? l["Alerts_HoursAgo", (int)age.TotalHours]
            : Bidi.LtrText(clock.ToLocal(createdAt).ToString("g", System.Globalization.CultureInfo.CurrentCulture));
    }
}
