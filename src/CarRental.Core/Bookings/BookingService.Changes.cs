using CarRental.Core.Billing;
using CarRental.Core.Common;
using CarRental.Core.Notifications;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Bookings;

/// <summary>Extension (D28) and reassign (D43): staff only, under the D31 car lock.</summary>
public partial class BookingService
{
    /// <summary>
    /// Moves the return later (D28) on a Confirmed or PickedUp booking. The new return must be on a
    /// 30-minute step, later than the current return and in the future. Days and totals are recalculated
    /// with the booking's saved daily price, driver fee and tax rate. Blocked when another booking holds
    /// the car (maintenance joins the check in Session 5). The renter is emailed the new return and total.
    /// <paramref name="rowVersion"/> is the version the staff member saw; if the booking changed since
    /// (for example reassigned at the same moment), nothing is changed and a concurrency conflict is returned.
    /// </summary>
    public async Task<Result> ExtendAsync(int bookingId, DateTime newReturnLocal, byte[] rowVersion)
    {
        if (!IsStaff)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        var newReturn = _clock.ToUtc(newReturnLocal);
        if (newReturn.IsFailure)
        {
            return Result.Failure(ClockErrors.InvalidLocalTime);
        }

        if (!BookingRules.IsOnStep(newReturnLocal))
        {
            return Result.Failure(BookingErrors.InvalidTimeStep, "ReturnLocal");
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var carId = await db.Bookings.Where(b => b.Id == bookingId).Select(b => (int?)b.CarId).SingleOrDefaultAsync();
        if (carId is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        await CarAvailability.LockCarAsync(db, carId.Value);
        var booking = await db.Bookings.SingleAsync(b => b.Id == bookingId);
        if (IsStale(booking, rowVersion) || booking.CarId != carId)
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        if (booking.Status is not (BookingStatus.Confirmed or BookingStatus.PickedUp))
        {
            return Result.Failure(BookingErrors.InvalidTransition);
        }

        var now = _clock.UtcNow;
        if (newReturn.Value <= booking.ReturnDate)
        {
            return Result.Failure(BookingErrors.ExtendNotLater, "ReturnLocal");
        }

        if (newReturn.Value <= now)
        {
            return Result.Failure(BookingErrors.ReturnInPast, "ReturnLocal");
        }

        var settings = await SettingsAsync(db);
        if (await CarAvailability.HasConflictAsync(db, booking.CarId, booking.PickupDate, newReturn.Value,
                settings.TurnaroundMinutes, now, excludeBookingId: booking.Id))
        {
            return Result.Failure(BookingErrors.CarNotAvailable);
        }

        var days = BookingPricing.RentalDays(_clock.ToLocal(booking.PickupDate).DateTime, newReturnLocal, booking.GraceMinutes); // saved grace (D25)
        var quote = BookingPricing.Quote(days, booking.DailyPrice, booking.WithDriver, booking.DriverDailyFee, booking.TaxPercent, booking.TripFees);
        var previousDays = booking.RentalDays;
        booking.ReturnDate = newReturn.Value;
        booking.RentalDays = days;
        booking.Subtotal = quote.Subtotal;
        booking.TaxAmount = quote.TaxAmount;
        booking.TotalAmount = quote.TotalAmount;
        await _invoicing.OnExtendedAsync(db, booking, previousDays); // D28, D39: the extra days as lines

        await _notifications.ToRenterAsync(db, booking, NotificationTemplateKeys.BookingExtended);
        return await SaveAsync(db, transaction);
    }

    /// <summary>
    /// Moves a Pending or Confirmed booking to another car (D43) under the new car's lock: the new car
    /// must be active, not out of service and free for the booking's dates. The saved price stays, unless
    /// <paramref name="recalculatePrice"/>: then the new car's daily price and its category's deposit are
    /// used; days, driver fee, tax rate and the cancellation policy stay as saved (D11). The renter is told.
    /// <paramref name="rowVersion"/> is the version the staff member saw; a changed booking returns a
    /// concurrency conflict.
    /// </summary>
    public async Task<Result> ReassignAsync(int bookingId, int newCarId, bool recalculatePrice, byte[] rowVersion)
    {
        if (!IsStaff)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        if (!await db.Bookings.AnyAsync(b => b.Id == bookingId))
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var car = await CarAvailability.LockCarAsync(db, newCarId);
        var booking = await db.Bookings.SingleAsync(b => b.Id == bookingId);
        if (IsStale(booking, rowVersion))
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        if (booking.Status is not (BookingStatus.Pending or BookingStatus.Confirmed))
        {
            return Result.Failure(BookingErrors.InvalidTransition);
        }

        if (car is null)
        {
            return Result.Failure(BookingErrors.CarNotFound, "CarId");
        }

        if (car.Id == booking.CarId)
        {
            return Result.Failure(BookingErrors.SameCar, "CarId");
        }

        if (!CarAvailability.IsBookable(car))
        {
            return Result.Failure(BookingErrors.CarNotBookable, "CarId");
        }

        var settings = await SettingsAsync(db);
        if (await CarAvailability.HasConflictAsync(db, car.Id, booking.PickupDate, booking.ReturnDate,
                settings.TurnaroundMinutes, _clock.UtcNow, excludeBookingId: booking.Id))
        {
            return Result.Failure(BookingErrors.CarNotAvailable);
        }

        var previousCarId = booking.CarId;
        booking.CarId = car.Id;
        if (recalculatePrice)
        {
            var quote = BookingPricing.Quote(booking.RentalDays, car.DailyPrice, booking.WithDriver, booking.DriverDailyFee, booking.TaxPercent, booking.TripFees);
            booking.DailyPrice = car.DailyPrice;
            booking.DepositAmount = await db.CarCategories.Where(c => c.Id == car.CategoryId).Select(c => c.DepositAmount).SingleAsync();
            booking.Subtotal = quote.Subtotal;
            booking.TaxAmount = quote.TaxAmount;
            booking.TotalAmount = quote.TotalAmount;

            // D43: a Confirmed booking with a new price gets a new rental invoice; its payments move over.
            if (booking.Status == BookingStatus.Confirmed && await Invoicing.CurrentAsync(db, booking.Id) is not null)
            {
                await _invoicing.VoidCurrentAsync(db, booking.Id, InvoiceVoidCause.Reassign, reason: null);
                var voided = await SaveAsync(db, transaction: null); // saved first: one current invoice at a time
                if (voided.IsFailure)
                {
                    return voided;
                }

                await _invoicing.IssueRentalAsync(db, booking);
            }
        }

        await _notifications.ToRenterAsync(db, booking, NotificationTemplateKeys.BookingReassigned);
        return await RefreshedAsync(await SaveAsync(db, transaction), previousCarId, car.Id);
    }
}
