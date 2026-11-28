using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;

namespace CarRental.Core.Bookings;

public partial class BookingService
{
    /// <summary>
    /// The confirm rules for a booking whose online payment just succeeded (D23 <c>AutoOnPayment</c>, D45), checked
    /// inside the webhook's transaction under the car lock it holds: those of <see cref="ConfirmAsync"/>, and for a
    /// late payment (<paramref name="late"/>) the pickup still ahead by at least <c>MinLeadTimeMinutes</c>, so paying
    /// late never gets a better result than paying on time. Changes nothing.
    /// </summary>
    internal async Task<List<Error>> ConfirmRuleErrorsForPaymentAsync(AppDbContext db, Booking booking, Car? car, RentalSettings settings, bool late)
    {
        var now = _clock.UtcNow;
        var errors = await ConfirmRuleErrorsAsync(db, booking, settings);
        if (car is null || !CarAvailability.IsBookable(car))
        {
            errors.Add(new Error(BookingErrors.CarNotBookable));
        }

        if (late && booking.PickupDate < now.AddMinutes(settings.MinLeadTimeMinutes))
        {
            errors.Add(new Error(booking.PickupDate <= now ? BookingErrors.PickupPassed : BookingErrors.TooSoon));
        }

        if (errors.Count == 0 && await CarAvailability.HasConflictAsync(db, booking.CarId, booking.PickupDate, booking.ReturnDate,
                settings.TurnaroundMinutes, now, excludeBookingId: booking.Id))
        {
            errors.Add(new Error(BookingErrors.CarNotAvailable));
        }

        return errors;
    }

    /// <summary>D45: the checks a late online payment must pass (the full confirm rules, lead time included).</summary>
    internal Task<List<Error>> LatePaymentRuleErrorsAsync(AppDbContext db, Booking booking, Car? car, RentalSettings settings) =>
        ConfirmRuleErrorsForPaymentAsync(db, booking, car, settings, late: true);

    /// <summary>
    /// Confirms a paid booking after <see cref="ConfirmRuleErrorsForPaymentAsync"/> passed. It is paid, so no
    /// payment deadline is set; a booking without a current invoice gets one, which takes its payments (D39, D45).
    /// </summary>
    internal async Task ConfirmAfterPaymentAsync(AppDbContext db, Booking booking)
    {
        booking.Status = BookingStatus.Confirmed;
        booking.ConfirmedAt = _clock.UtcNow;
        booking.ExpiredFromStatus = null;
        booking.ExpiresAt = null;
        if (await Billing.Invoicing.CurrentAsync(db, booking.Id) is null)
        {
            await _invoicing.IssueRentalAsync(db, booking);
        }

        await _notifications.ToRenterAsync(db, booking, NotificationTemplateKeys.BookingConfirmed);
    }

    /// <summary>D45: operations are told that an online payment must be refunded in the gateway dashboard.</summary>
    internal Task NotifyPaymentNeedsRefundAsync(AppDbContext db, Booking booking, decimal amount) =>
        _notifications.ToOperationsAsync(db, booking, NotificationTemplateKeys.PaymentNeedsRefund, amount);

    /// <summary>The renter is told that a payment (staff cash or card, or an accepted online payment) was received (Instructions §7).</summary>
    internal Task NotifyPaymentReceivedAsync(AppDbContext db, Booking booking, decimal amount) =>
        _notifications.ToRenterAsync(db, booking, NotificationTemplateKeys.PaymentReceived, amount);

    /// <summary>After a committed online payment, brings the car's display status up to date (D32).</summary>
    internal Task RefreshCarAsync(int carId) => _carStatus.RefreshAsync(carId);
}
