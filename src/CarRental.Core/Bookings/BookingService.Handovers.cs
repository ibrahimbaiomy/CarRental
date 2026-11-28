using CarRental.Core.Attachments;
using CarRental.Core.Billing;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Handovers;
using CarRental.Core.Maintenance;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Bookings;

/// <summary>
/// Pickup and return handovers (D56). They are lifecycle transitions (Confirmed → PickedUp → Completed),
/// so they live here with the other transitions (D30). Both run under the D31 car lock and take the
/// version the screen loaded (D55). Staff only (Admin, Operations, Reception).
/// </summary>
public partial class BookingService
{
    /// <summary>Photos of a handover can be removed by Admin only (they are evidence, D56).</summary>
    public bool CanDeleteHandoverPhotos => _currentUser.IsInRole(AppRoles.Admin);

    /// <summary>
    /// Confirmed → PickedUp (D56). Allowed from the company-local day of pickup; an early pickup keeps the
    /// booked dates and price. Refused while the payment deadline has passed (the booking no longer holds
    /// the car, D51), while another booking of the car is PickedUp, while a maintenance record covers the
    /// rental, and (early pickup) while another booking still holds the car before the booked pickup. The
    /// customer confirm rules run again (D16). The odometer cannot be below the car's mileage. Clears
    /// <c>ExpiresAt</c>: the balance is collected at pickup (D51).
    /// </summary>
    public async Task<Result> PickupAsync(int bookingId, HandoverPickupDto dto, byte[] rowVersion)
    {
        ArgumentNullException.ThrowIfNull(dto);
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
        var booking = await db.Bookings.SingleAsync(b => b.Id == bookingId);
        if (IsStale(booking, rowVersion) || booking.CarId != carId || car is null)
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        if (booking.Status != BookingStatus.Confirmed)
        {
            return Result.Failure(BookingErrors.InvalidTransition);
        }

        var now = _clock.UtcNow;
        if (booking.ExpiresAt <= now)
        {
            return Result.Failure(HandoverErrors.BookingLapsed);
        }

        var settings = await SettingsAsync(db);
        var errors = new List<Error>();
        if (_clock.Today < LocalDay(booking.PickupDate))
        {
            errors.Add(new Error(HandoverErrors.PickupTooEarly));
        }

        if (!CarAvailability.IsBookable(car))
        {
            errors.Add(new Error(BookingErrors.CarNotBookable));
        }

        if (await db.Bookings.AnyAsync(b => b.CarId == car.Id && b.Id != booking.Id && b.Status == BookingStatus.PickedUp))
        {
            errors.Add(new Error(HandoverErrors.CarStillRented));
        }

        var from = now < booking.PickupDate ? now : booking.PickupDate;
        if (await CarAvailability.MaintenanceConflicting(db, from, booking.ReturnDate, 0).AnyAsync(m => m.CarId == car.Id))
        {
            errors.Add(new Error(HandoverErrors.CarInMaintenance));
        }

        if (now < booking.PickupDate
            && await CarAvailability.Conflicting(db, now, booking.PickupDate, settings.TurnaroundMinutes, now, booking.Id)
                .AnyAsync(b => b.CarId == car.Id && b.Status != BookingStatus.PickedUp))
        {
            errors.Add(new Error(BookingErrors.CarNotAvailable));
        }

        errors.AddRange(await ConfirmRuleErrorsAsync(db, booking, settings));
        if (dto.Odometer < car.Mileage)
        {
            errors.Add(new Error(HandoverErrors.OdometerBelowCurrent, nameof(dto.Odometer)));
        }

        if (booking.DepositAmount > 0m && dto.DepositMethod is not (PaymentMethod.Cash or PaymentMethod.Card))
        {
            errors.Add(new Error(BillingErrors.MethodNotAllowed, nameof(dto.DepositMethod)));
        }

        if (errors.Count > 0)
        {
            return Result.Failure(errors);
        }

        db.Handovers.Add(new Handover
        {
            BookingId = booking.Id,
            Type = HandoverType.Pickup,
            Odometer = dto.Odometer,
            FuelLevel = dto.FuelLevel,
            DamageNotes = Clean(dto.DamageNotes, 2000),
            HandledByUserId = _currentUser.UserId,
            HandledAt = now,
        });
        car.Mileage = dto.Odometer;
        booking.Status = BookingStatus.PickedUp;
        booking.ExpiresAt = null;
        if (booking.DepositAmount > 0m)
        {
            // D40: the deposit is collected here, by cash or card, and held apart from the invoice.
            _invoicing.AddPayment(db, await Invoicing.PaymentsAsync(db, booking.Id), booking, current: null,
                PaymentKind.Deposit, booking.DepositAmount, dto.DepositMethod);
        }
        return await RefreshedAsync(await SaveAsync(db, transaction), car.Id);
    }

    /// <summary>Late hours and fee if the car came back at <paramref name="actualReturnLocal"/> (empty = now), D25.</summary>
    public async Task<Result<ReturnPreviewDto>> PreviewReturnAsync(int bookingId, DateTime? actualReturnLocal)
    {
        if (!IsStaff)
        {
            return Result<ReturnPreviewDto>.Failure(CommonErrors.Forbidden);
        }

        var actual = ActualReturn(actualReturnLocal);
        if (actual.IsFailure)
        {
            return Result<ReturnPreviewDto>.FromFailure(actual);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var booking = await db.Bookings.AsNoTracking().SingleOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
        {
            return Result<ReturnPreviewDto>.Failure(CommonErrors.NotFound);
        }

        var (hours, fee) = LateFee(booking, actual.Value);
        var held = Invoicing.DepositHeld(await db.Payments.AsNoTracking().Where(p => p.BookingId == bookingId).ToListAsync());
        return new ReturnPreviewDto(actual.Value, hours, fee, held);
    }

    /// <summary>
    /// PickedUp → Completed (D56). The actual return time is now or an earlier time entered by staff (never
    /// in the future, never before the pickup); late hours and fee are calculated once with the values
    /// saved on the booking (D11, D25), stored and billed on the rental invoice with any extra charges (D39). The odometer cannot be below
    /// the pickup reading. Damage that needs repair opens an open Repair maintenance record from the return
    /// time in the same transaction (D31); held bookings it overlaps are emailed to operations.
    /// </summary>
    public async Task<Result> ReturnAsync(int bookingId, HandoverReturnDto dto, byte[] rowVersion)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (!IsStaff)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        var actual = ActualReturn(dto.ActualReturnLocal);
        if (actual.IsFailure)
        {
            return actual;
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var carId = await db.Bookings.Where(b => b.Id == bookingId).Select(b => (int?)b.CarId).SingleOrDefaultAsync();
        if (carId is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var car = await CarAvailability.LockCarAsync(db, carId.Value);
        var booking = await db.Bookings.SingleAsync(b => b.Id == bookingId);
        if (IsStale(booking, rowVersion) || booking.CarId != carId || car is null)
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        if (booking.Status != BookingStatus.PickedUp)
        {
            return Result.Failure(BookingErrors.InvalidTransition);
        }

        var now = _clock.UtcNow;
        var errors = new List<Error>();
        var pickup = await db.Handovers.AsNoTracking()
            .SingleOrDefaultAsync(h => h.BookingId == booking.Id && h.Type == HandoverType.Pickup);
        if (pickup is not null && actual.Value < pickup.HandledAt)
        {
            errors.Add(new Error(HandoverErrors.ReturnBeforePickup, nameof(dto.ActualReturnLocal)));
        }

        if (dto.Odometer < (pickup?.Odometer ?? 0))
        {
            errors.Add(new Error(HandoverErrors.OdometerBelowPickup, nameof(dto.Odometer)));
        }

        var notes = Clean(dto.DamageNotes, 2000);
        if (dto.NeedsRepair && notes is null)
        {
            errors.Add(new Error(HandoverErrors.DamageNotesRequired, nameof(dto.DamageNotes)));
        }

        errors.AddRange(ExtraChargeErrors(dto.ExtraCharges));
        if (dto.DepositRefundMethod is not (PaymentMethod.Cash or PaymentMethod.Card))
        {
            errors.Add(new Error(BillingErrors.MethodNotAllowed, nameof(dto.DepositRefundMethod)));
        }

        if (errors.Count > 0)
        {
            return Result.Failure(errors);
        }

        var (hours, fee) = LateFee(booking, actual.Value);
        booking.LateHours = hours;
        booking.LateFeeAmount = fee;
        booking.Status = BookingStatus.Completed;
        await _invoicing.OnReturnedAsync(db, booking, dto.ExtraCharges); // D39: late fee and extras; final from now on
        await SettleDepositAsync(db, booking, dto);
        if (dto.Odometer > car.Mileage)
        {
            car.Mileage = dto.Odometer;
        }

        var handover = db.Handovers.Add(new Handover
        {
            BookingId = booking.Id,
            Type = HandoverType.Return,
            Odometer = dto.Odometer,
            FuelLevel = dto.FuelLevel,
            DamageNotes = notes,
            HandledByUserId = _currentUser.UserId,
            HandledAt = actual.Value,
        }).Entity;

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        if (dto.NeedsRepair)
        {
            // The booking is Completed now, so it is not among the bookings the record overlaps.
            var record = db.MaintenanceRecords.Add(new MaintenanceRecord
            {
                CarId = car.Id,
                Type = MaintenanceType.Repair,
                StartDate = actual.Value,
                Notes = notes,
            }).Entity;
            await db.SaveChangesAsync();
            handover.MaintenanceRecordId = record.Id;

            var overlapped = await MaintenanceService.NewlyOverlappedAsync(db, car.Id, null, record.StartDate, null, now);
            if (overlapped.Count > 0)
            {
                await _maintenance.NotifyOverlapAsync(db, record, car, overlapped.Select(b => b.Number).ToList());
            }
        }

        return await RefreshedAsync(await SaveAsync(db, transaction), car.Id);
    }

    /// <summary>
    /// Adds a photo to a handover (jpg/png/webp, stored as uploaded, private; at most
    /// <see cref="UploadOptions.MaxPhotosPerHandover"/>). Allowed any time after the handover is saved.
    /// </summary>
    public async Task<Result<AttachmentDto>> UploadHandoverPhotoAsync(int handoverId, string? fileName, Stream content, CancellationToken cancellationToken = default)
    {
        if (!IsStaff)
        {
            return Result<AttachmentDto>.Failure(CommonErrors.Forbidden);
        }

        await using (var db = await _contextFactory.CreateDbContextAsync(cancellationToken))
        {
            if (!await db.Handovers.AnyAsync(h => h.Id == handoverId, cancellationToken))
            {
                return Result<AttachmentDto>.Failure(CommonErrors.NotFound);
            }

            var count = await db.Attachments.CountAsync(
                a => a.EntityType == AttachmentEntityTypes.Handover && a.EntityId == handoverId, cancellationToken);
            if (count >= _uploadOptions.MaxPhotosPerHandover)
            {
                return Result<AttachmentDto>.Failure(HandoverErrors.TooManyPhotos);
            }
        }

        return await _attachments.StorePrivateAsync(AttachmentEntityTypes.Handover, handoverId, AttachmentKind.Other, fileName, content,
            cancellationToken, UploadKind.HandoverPhoto);
    }

    /// <summary>Soft deletes a handover photo (Admin only: photos are evidence, D56).</summary>
    public async Task<Result> DeleteHandoverPhotoAsync(int handoverId, long attachmentId)
    {
        if (!CanDeleteHandoverPhotos)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        return await _attachments.SoftDeleteAsync(AttachmentEntityTypes.Handover, handoverId, attachmentId);
    }

    /// <summary>The handovers of a booking with their photos, for the details popup.</summary>
    private async Task<IReadOnlyList<HandoverDto>> HandoversAsync(AppDbContext db, int bookingId)
    {
        var rows = await db.Handovers.AsNoTracking()
            .Where(h => h.BookingId == bookingId)
            .OrderBy(h => h.Type)
            .Select(h => new
            {
                h.Id,
                h.Type,
                h.Odometer,
                h.FuelLevel,
                h.DamageNotes,
                HandledBy = db.Users.Where(u => u.Id == h.HandledByUserId).Select(u => u.FullName).FirstOrDefault(),
                h.HandledAt,
                h.MaintenanceRecordId,
            })
            .ToListAsync();

        var list = new List<HandoverDto>();
        foreach (var h in rows)
        {
            var photos = await _attachments.ListAsync(AttachmentEntityTypes.Handover, h.Id);
            list.Add(new HandoverDto(h.Id, h.Type, h.Odometer, h.FuelLevel, h.DamageNotes, h.HandledBy, h.HandledAt,
                h.MaintenanceRecordId is not null, photos));
        }

        return list;
    }

    /// <summary>
    /// D40 at return: the held deposit pays the unpaid invoice amount first (DepositApplied, when chosen) and
    /// the rest goes back to the renter (DepositRefund) by the chosen method.
    /// </summary>
    private async Task SettleDepositAsync(AppDbContext db, Booking booking, HandoverReturnDto dto)
    {
        var payments = await Invoicing.PaymentsAsync(db, booking.Id);
        var invoice = await Invoicing.CurrentAsync(db, booking.Id);
        var money = Invoicing.Money(booking, invoice, payments);
        if (money.DepositHeld <= 0m)
        {
            return;
        }

        var apply = dto.ApplyDepositToBalance ? Math.Min(money.DepositHeld, money.BalanceDue) : 0m;
        if (apply > 0m)
        {
            var depositMethod = payments.Where(p => p.Kind == PaymentKind.Deposit).OrderBy(p => p.Id).Last().Method;
            _invoicing.AddPayment(db, payments, booking, invoice, PaymentKind.DepositApplied, apply, depositMethod);
        }

        if (money.DepositHeld - apply > 0m)
        {
            _invoicing.AddPayment(db, payments, booking, invoice, PaymentKind.DepositRefund, money.DepositHeld - apply, dto.DepositRefundMethod);
        }
    }

    /// <summary>Each extra charge needs a description and an amount above 0 (2 decimals); at most 20 per return.</summary>
    private static List<Error> ExtraChargeErrors(IReadOnlyList<ExtraChargeDto> extras)
    {
        var errors = new List<Error>();
        if (extras.Count > ExtraChargeDto.MaxPerReturn)
        {
            errors.Add(new Error(BillingErrors.TooManyExtras, nameof(HandoverReturnDto.ExtraCharges)));
            return errors;
        }

        for (var i = 0; i < extras.Count; i++)
        {
            var field = $"{nameof(HandoverReturnDto.ExtraCharges)}[{i}]";
            var description = extras[i].Description?.Trim();
            if (string.IsNullOrEmpty(description) || description.Length > 200)
            {
                errors.Add(new Error(BillingErrors.ExtraDescriptionRequired, field));
            }

            var amount = extras[i].Amount;
            if (amount <= 0m || amount > 1_000_000m || BookingPricing.Round(amount) != amount)
            {
                errors.Add(new Error(BillingErrors.ExtraAmountInvalid, field));
            }
        }

        return errors;
    }

    private static (int Hours, decimal Fee) LateFee(Booking booking, DateTimeOffset actualReturn) =>
        BookingPricing.LateFee(booking.ReturnDate, actualReturn, booking.GraceMinutes, booking.LateFeePerHour,
            booking.DailyPrice + (booking.WithDriver ? booking.DriverDailyFee : 0m));

    /// <summary>Now, or the entered company-local time in UTC (D52); never in the future.</summary>
    private Result<DateTimeOffset> ActualReturn(DateTime? actualReturnLocal)
    {
        var now = _clock.UtcNow;
        if (actualReturnLocal is not DateTime local)
        {
            return now;
        }

        var utc = _clock.ToUtc(local);
        if (utc.IsFailure)
        {
            return Result<DateTimeOffset>.Failure(ClockErrors.InvalidLocalTime, nameof(HandoverReturnDto.ActualReturnLocal));
        }

        return utc.Value > now
            ? Result<DateTimeOffset>.Failure(HandoverErrors.ReturnInFuture, nameof(HandoverReturnDto.ActualReturnLocal))
            : utc.Value;
    }

    private DateOnly LocalDay(DateTimeOffset utc) => DateOnly.FromDateTime(_clock.ToLocal(utc).DateTime);
}
