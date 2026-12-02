using CarRental.Core.Billing;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Bookings;

public sealed record CancellationPreviewDto(bool IsFree, decimal Fee, decimal Tax, decimal Total);

/// <summary>
/// Lifecycle transitions (D30). Only these methods change <see cref="Booking.Status"/>. Staff actions and
/// the renter cancel take the <c>RowVersion</c> the screen loaded: a booking changed since then returns
/// <see cref="CommonErrors.ConcurrencyConflict"/> and nothing is changed, so the shown state (and fee) is
/// what the action applies to.
/// </summary>
public partial class BookingService
{
    /// <summary>
    /// Pending → Confirmed, or staff Expired → Confirmed (D30, D45). Runs under the D31 car lock and
    /// re-checks overlap. Confirm rules (D16, D31): not blacklisted, license data complete, license valid
    /// through the return date, minimum age on the pickup date, car active and not out of service, car
    /// still free. An expired booking also needs its pickup still in the future (no lead-time limit).
    /// </summary>
    public async Task<Result> ConfirmAsync(int bookingId, byte[] rowVersion)
    {
        if (!IsStaff)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var carId = await db.Bookings.Where(b => b.Id == bookingId).Select(b => (int?)b.CarId).SingleOrDefaultAsync();
        if (carId is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var car = await CarAvailability.LockCarAsync(db, carId.Value);

        // Read the booking after the lock so its state is current. If it changed since the screen loaded
        // it (for example moved to another car, so the lock held is the wrong one), report a conflict.
        var booking = await db.Bookings.SingleAsync(b => b.Id == bookingId);
        if (IsStale(booking, rowVersion) || booking.CarId != carId)
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        var now = _clock.UtcNow;
        var expired = booking.Status == BookingStatus.Expired
            || (booking.Status == BookingStatus.Pending && booking.ExpiresAt <= now);
        if (booking.Status is not (BookingStatus.Pending or BookingStatus.Expired))
        {
            return Result.Failure(BookingErrors.InvalidTransition);
        }

        var settings = await SettingsAsync(db);
        var errors = await ConfirmRuleErrorsAsync(db, booking, settings);
        if (car is null || !CarAvailability.IsBookable(car))
        {
            errors.Add(new Error(BookingErrors.CarNotBookable));
        }

        if (expired && booking.PickupDate <= now)
        {
            errors.Add(new Error(BookingErrors.PickupPassed));
        }

        if (errors.Count == 0 && await CarAvailability.HasConflictAsync(db, booking.CarId, booking.PickupDate, booking.ReturnDate,
                settings.TurnaroundMinutes, now, excludeBookingId: booking.Id))
        {
            errors.Add(new Error(BookingErrors.CarNotAvailable));
        }

        if (errors.Count > 0)
        {
            return Result.Failure(errors);
        }

        booking.Status = BookingStatus.Confirmed;
        booking.ConfirmedAt = now;
        booking.ExpiredFromStatus = null;
        booking.ExpiresAt = PaymentDeadline(settings, now, booking.PickupDate);

        // D39, D45: a new rental invoice (one voided on expiry stays void); payments on the booking move onto it.
        if (await Invoicing.CurrentAsync(db, booking.Id) is null)
        {
            await _invoicing.IssueRentalAsync(db, booking);
        }

        await _notifications.ToRenterAsync(db, booking, NotificationTemplateKeys.BookingConfirmed);
        return await RefreshedAsync(await SaveAsync(db, transaction), booking.CarId);
    }

    /// <summary>The fee the renter or staff will see before cancelling (D24), from the saved policy.</summary>
    public async Task<Result<CancellationPreviewDto>> PreviewCancellationAsync(int bookingId)
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var booking = await db.Bookings.AsNoTracking().SingleOrDefaultAsync(b => b.Id == bookingId);
        var access = await CancelAccessAsync(db, booking);
        if (access.IsFailure)
        {
            return Result<CancellationPreviewDto>.FromFailure(access);
        }

        var charge = CancellationCharge(booking!, _clock.UtcNow);
        return new CancellationPreviewDto(charge.Total == 0m, charge.Fee, charge.Tax, charge.Total);
    }

    /// <summary>The no-show fee staff see before marking (D24): the saved policy without a free window.</summary>
    public async Task<Result<CancellationPreviewDto>> PreviewNoShowAsync(int bookingId)
    {
        if (!IsStaff)
        {
            return Result<CancellationPreviewDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var booking = await db.Bookings.AsNoTracking().SingleOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
        {
            return Result<CancellationPreviewDto>.Failure(CommonErrors.NotFound);
        }

        var charge = NoShowCharge(booking);
        return new CancellationPreviewDto(charge.Total == 0m, charge.Fee, charge.Tax, charge.Total);
    }

    /// <summary>
    /// Pending or Confirmed → Cancelled (D24, D30). Pending is free. Confirmed pays the saved-policy fee
    /// after the free window, calculated once and stored with its tax. The renter can cancel their own
    /// booking until pickup time; staff any time and must give a reason. The current invoice is voided; a
    /// fee above 0 is billed as a CancellationFee invoice that takes the paid amounts first, and the rest is
    /// stored as the refund due (D24, D39).
    /// </summary>
    public async Task<Result> CancelAsync(int bookingId, string? reason, byte[] rowVersion)
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var booking = await db.Bookings.SingleOrDefaultAsync(b => b.Id == bookingId);
        var access = await CancelAccessAsync(db, booking, rowVersion);
        if (access.IsFailure)
        {
            return access;
        }

        if (IsStaff && string.IsNullOrWhiteSpace(reason))
        {
            return Result.Failure(BookingErrors.ReasonRequired, "Reason");
        }

        var now = _clock.UtcNow;
        var charge = CancellationCharge(booking!, now);
        booking!.Status = BookingStatus.Cancelled;
        booking.CancelledAt = now;
        booking.CancellationReason = Clean(reason, 500);
        booking.CancellationFeeAmount = charge.Fee;
        booking.CancellationFeeTax = charge.Tax;
        booking.ExpiresAt = null;
        (booking.CancellationTakenFromPaid, booking.CancellationRefund) =
            await _invoicing.SettleCancellationAsync(db, booking, InvoiceVoidCause.Cancellation);

        await _notifications.ToRenterAsync(db, booking, NotificationTemplateKeys.BookingCancelled);
        return await RefreshedAsync(await SaveAsync(db, transaction: null), booking.CarId);
    }

    /// <summary>
    /// Confirmed → NoShow (D24): staff only, after pickup time + the booking's saved GraceMinutes (D25). Charged like a late
    /// cancellation with the saved policy and no free window; calculated once and stored.
    /// </summary>
    public async Task<Result> MarkNoShowAsync(int bookingId, string? reason, byte[] rowVersion)
    {
        if (!IsStaff)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var booking = await db.Bookings.SingleOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        if (IsStale(booking, rowVersion))
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        if (booking.Status != BookingStatus.Confirmed)
        {
            return Result.Failure(BookingErrors.InvalidTransition);
        }

        var now = _clock.UtcNow;
        if (now < booking.PickupDate.AddMinutes(booking.GraceMinutes)) // saved grace (D25)
        {
            return Result.Failure(BookingErrors.NoShowTooEarly);
        }

        var charge = NoShowCharge(booking);
        booking.Status = BookingStatus.NoShow;
        booking.CancelledAt = now;
        booking.CancellationReason = Clean(reason, 500);
        booking.CancellationFeeAmount = charge.Fee;
        booking.CancellationFeeTax = charge.Tax;
        booking.ExpiresAt = null;
        (booking.CancellationTakenFromPaid, booking.CancellationRefund) =
            await _invoicing.SettleCancellationAsync(db, booking, InvoiceVoidCause.NoShow);
        return await RefreshedAsync(await SaveAsync(db, transaction: null), booking.CarId);
    }

    /// <summary>
    /// System job (D44, D51): Pending or Confirmed bookings whose ExpiresAt passed become Expired, with
    /// the status they expired from (D45), and the renter is told. No fee. Availability already ignores
    /// them, so the car is free even before this runs. An expired Confirmed booking's invoice is voided (D51).
    /// </summary>
    /// <returns>Number of bookings expired.</returns>
    public async Task<int> ExpireDueAsync(int batchSize = 100, CancellationToken cancellationToken = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var now = _clock.UtcNow;
        var due = await db.Bookings
            .Where(b => (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed) && b.ExpiresAt != null && b.ExpiresAt <= now)
            .OrderBy(b => b.ExpiresAt)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        var expired = 0;
        foreach (var booking in due)
        {
            if (booking.Status == BookingStatus.Confirmed)
            {
                await _invoicing.VoidCurrentAsync(db, booking.Id, InvoiceVoidCause.Expiry, reason: null); // D51, no fee
            }

            booking.ExpiredFromStatus = booking.Status;
            booking.Status = BookingStatus.Expired;
            await _notifications.ToRenterAsync(db, booking, NotificationTemplateKeys.BookingExpired);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                expired++;
            }
            catch (DbUpdateConcurrencyException)
            {
                // Confirmed, paid or cancelled at the same moment: leave it; the next run re-reads it.
                db.ChangeTracker.Clear();
            }
        }

        return expired;
    }

    /// <summary>
    /// Called by billing (cash/card recorded by staff) and the payment webhook (Session 7) inside their own
    /// transaction once the required payment succeeded (D44, D50, D51): clears ExpiresAt, and a paid
    /// Pending booking waits for staff without expiring while operations are told. Automatic
    /// confirmation on payment (AutoOnPayment) is wired with the webhook in Session 7.
    /// </summary>
    internal async Task OnRequiredPaymentReceivedAsync(AppDbContext db, Booking booking)
    {
        booking.ExpiresAt = null;
        if (booking.Status == BookingStatus.Pending)
        {
            await _notifications.ToOperationsAsync(db, booking, NotificationTemplateKeys.BookingPaidAwaitingConfirmation);
        }
    }

    /// <summary>
    /// D51: staff move a running payment deadline later (on a 30-minute step, at most the pickup time; to
    /// drop it, waive it). A deadline that already passed is not moved: the booking no longer holds the car,
    /// so it goes through Expired → Confirmed with the full confirm rules (D45).
    /// </summary>
    public async Task<Result> ExtendPaymentDeadlineAsync(int bookingId, DateTime newDeadlineLocal, byte[] rowVersion)
    {
        var newDeadline = _clock.ToUtc(newDeadlineLocal);
        if (newDeadline.IsFailure)
        {
            return Result.Failure(ClockErrors.InvalidLocalTime);
        }

        if (!BookingRules.IsOnStep(newDeadlineLocal))
        {
            return Result.Failure(BookingErrors.InvalidTimeStep, "DeadlineLocal");
        }

        return await ChangeDeadlineAsync(bookingId, rowVersion, booking =>
        {
            if (newDeadline.Value <= booking.ExpiresAt)
            {
                return new Error(BookingErrors.DeadlineNotLater, "DeadlineLocal");
            }

            if (newDeadline.Value > booking.PickupDate)
            {
                return new Error(BookingErrors.DeadlineAfterPickup, "DeadlineLocal");
            }

            booking.ExpiresAt = newDeadline.Value;
            return null;
        });
    }

    /// <summary>D51: staff drop a running payment deadline; the balance is then collected at pickup.</summary>
    public Task<Result> WaivePaymentDeadlineAsync(int bookingId, byte[] rowVersion) =>
        ChangeDeadlineAsync(bookingId, rowVersion, booking =>
        {
            booking.ExpiresAt = null;
            return null;
        });

    private async Task<Result> ChangeDeadlineAsync(int bookingId, byte[] rowVersion, Func<Booking, Error?> change)
    {
        if (!IsStaff)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var booking = await db.Bookings.SingleOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        if (IsStale(booking, rowVersion))
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        if (booking.Status is not (BookingStatus.Pending or BookingStatus.Confirmed) || booking.ExpiresAt is null)
        {
            return Result.Failure(BookingErrors.NoDeadline);
        }

        if (booking.ExpiresAt <= _clock.UtcNow)
        {
            return Result.Failure(BookingErrors.DeadlinePassed);
        }

        var error = change(booking);
        return error is null ? await SaveAsync(db, transaction: null) : Result.Failure([error]);
    }

    // ---------- helpers ----------

    /// <summary>D16/D31 customer rules for confirmation (all errors at once).</summary>
    internal async Task<List<Error>> ConfirmRuleErrorsAsync(AppDbContext db, Booking booking, RentalSettings settings)
    {
        var errors = new List<Error>();
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == booking.CustomerId);

        if (customer.IsBlacklisted)
        {
            errors.Add(new Error(BookingErrors.CustomerBlacklisted));
        }

        var license = CustomerLicense.Status(customer.NationalId, customer.LicenseNumber, customer.LicenseExpiry, customer.DateOfBirth,
            _clock.Today, settings.MinRenterAge);
        if (!license.IsComplete)
        {
            errors.Add(new Error(BookingErrors.LicenseIncomplete));
            return errors;
        }

        var returnDay = DateOnly.FromDateTime(_clock.ToLocal(booking.ReturnDate).DateTime);
        if (customer.LicenseExpiry < returnDay)
        {
            errors.Add(new Error(BookingErrors.LicenseExpiresBeforeReturn));
        }

        var pickupDay = DateOnly.FromDateTime(_clock.ToLocal(booking.PickupDate).DateTime);
        if (CustomerLicense.AgeOn(customer.DateOfBirth!.Value, pickupDay) < settings.MinRenterAge)
        {
            errors.Add(new Error(BookingErrors.UnderMinimumAge));
        }

        return errors;
    }

    /// <summary>
    /// D51: with payment after confirmation and a positive due time, the payment deadline is
    /// ConfirmedAt + hours, unless that falls after pickup (the balance is then collected at pickup).
    /// </summary>
    private static DateTimeOffset? PaymentDeadline(RentalSettings settings, DateTimeOffset confirmedAt, DateTimeOffset pickup)
    {
        if (settings.OnlinePaymentTiming != OnlinePaymentTiming.AfterConfirmation || settings.ConfirmedPaymentDueHours <= 0)
        {
            return null;
        }

        var deadline = confirmedAt.AddHours(settings.ConfirmedPaymentDueHours);
        return deadline > pickup ? null : deadline;
    }

    private static CancellationCharge NoShowCharge(Booking booking) =>
        BookingPricing.CancellationFee(booking.CancellationFeeMode, booking.CancellationFeeValue,
            booking.Subtotal, booking.CancellationFeeTaxable, booking.TaxPercent);

    /// <summary>Pending: free. Confirmed: free until pickup − saved free hours, then the saved-policy fee (D24).</summary>
    private static CancellationCharge CancellationCharge(Booking booking, DateTimeOffset now)
    {
        if (booking.Status != BookingStatus.Confirmed || now <= booking.PickupDate.AddHours(-booking.FreeCancellationHours))
        {
            return new CancellationCharge(0m, 0m);
        }

        return BookingPricing.CancellationFee(booking.CancellationFeeMode, booking.CancellationFeeValue,
            booking.Subtotal, booking.CancellationFeeTaxable, booking.TaxPercent);
    }

    /// <summary>
    /// Staff may cancel any Pending/Confirmed booking; a renter only their own, Confirmed only before pickup.
    /// The version is checked after ownership, so a renter never learns anything about another booking.
    /// </summary>
    private async Task<Result> CancelAccessAsync(AppDbContext db, Booking? booking, byte[]? rowVersion = null)
    {
        // Staff (D14) or a renter for their own booking; any other role (Accountant) has no cancel right at all.
        if (!IsStaff && !_currentUser.IsInRole(AppRoles.Customer))
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        if (booking is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        if (!IsStaff)
        {
            var own = _currentUser.IsInRole(AppRoles.Customer) && _currentUser.UserId is int userId
                && await db.Customers.AnyAsync(c => c.Id == booking.CustomerId && c.ApplicationUserId == userId);
            if (!own)
            {
                // Someone else's booking looks like a missing one (D14, D48).
                return Result.Failure(CommonErrors.NotFound);
            }
        }

        if (rowVersion is not null && IsStale(booking, rowVersion))
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        if (booking.Status is not (BookingStatus.Pending or BookingStatus.Confirmed))
        {
            return Result.Failure(BookingErrors.InvalidTransition);
        }

        if (!IsStaff && booking.Status == BookingStatus.Confirmed && _clock.UtcNow >= booking.PickupDate)
        {
            return Result.Failure(BookingErrors.CancelAfterPickup);
        }

        return Result.Success();
    }

    /// <summary>True when the booking changed since the screen loaded <paramref name="seen"/>.</summary>
    private static bool IsStale(Booking booking, byte[] seen) => !booking.RowVersion.AsSpan().SequenceEqual(seen);

    private static async Task<Result> SaveAsync(AppDbContext db, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction)
    {
        try
        {
            await db.SaveChangesAsync();
            if (transaction is not null)
            {
                await transaction.CommitAsync();
            }

            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }
    }

    private static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }
}
