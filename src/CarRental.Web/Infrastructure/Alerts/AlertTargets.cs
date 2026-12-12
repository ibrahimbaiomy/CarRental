using CarRental.Core.Alerts;
using CarRental.Web.Infrastructure.Localization;
using Microsoft.Extensions.Localization;

namespace CarRental.Web.Infrastructure.Alerts;

/// <summary>
/// Opens what an alert points to (D72), per circuit: the bell, its toasts and the alerts page ask here; the staff
/// layout's AlertTargetHost shows the booking, incident or maintenance popup over the current page. The target id
/// stays in this server-side state, never in a URL or the markup (D48).
/// </summary>
public sealed class AlertTargets
{
    private readonly StaffAlertService _alerts;
    private readonly BlazorKit.Feedback.ToastService _toasts;
    private readonly IStringLocalizer<SharedResource> _l;

    public AlertTargets(StaffAlertService alerts, BlazorKit.Feedback.ToastService toasts, IStringLocalizer<SharedResource> l)
    {
        _alerts = alerts;
        _toasts = toasts;
        _l = l;
    }

    /// <summary>Raised with the target to show (the host is on the circuit's renderer: it uses InvokeAsync).</summary>
    public event Func<StaffAlertTargetDto, Task>? Requested;

    /// <summary>Marks the alert read and shows its target; a deleted target says so in a warning toast.</summary>
    public async Task OpenAsync(long alertId)
    {
        var result = await _alerts.OpenAsync(alertId);
        if (result.IsFailure)
        {
            _toasts.Show(_l.ErrorText(result.Errors[0]), BlazorKit.Feedback.ToastTone.Warning);
            return;
        }

        if (Requested is { } requested)
        {
            await requested(result.Value);
        }
    }
}
