using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;

namespace CarRental.Core.Bookings;

public partial class BookingService
{
    /// <summary>
    /// Confirms a booking whose required online payment just succeeded (D23 <c>AutoOnPayment</c>, D45), inside the
    /// webhook's transaction and under the car lock it holds. The confirm rules of <see cref="ConfirmAsync"/>
    /// apply; a late payment (<paramref name="late"/>) also needs the pickup still ahead by at least
    /// <c>MinLeadTimeMinutes</c>, so paying late never gets a better result than paying on time. The booking is
    /// paid, so no payment deadline is set. Nothing changes when a rule fails.
    /// </summary>
    /// <returns>The failed rules; empty when the booking is now Confirmed.</returns>
    internal async Task<List<Error>> ConfirmAfterPaymentAsync(AppDbContext db, Booking booking, Car? car, RentalSettings settings, bool late)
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

        if (errors.Count > 0)
        {
            return errors;
        }

        booking.Status = BookingStatus.Confirmed;
        booking.ConfirmedAt = now;
        booking.ExpiredFromStatus = null;
        booking.ExpiresAt = null;

        // D39, D45: a new rental invoice (one voided on expiry stays void); the payment moves onto it.
        if (await Billing.Invoicing.CurrentAsync(db, booking.Id) is null)
        {
            await _invoicing.IssueRentalAsync(db, booking);
        }

        await _notifications.ToRenterAsync(db, booking, NotificationTemplateKeys.BookingConfirmed);
        return errors;
    }

    /// <summary>After a committed online payment, brings the car's display status up to date (D32).</summary>
    internal Task RefreshCarAsync(int carId) => _carStatus.RefreshAsync(carId);
}
