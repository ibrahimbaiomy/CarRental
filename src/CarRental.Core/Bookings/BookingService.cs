using CarRental.Core.Attachments;
using CarRental.Core.Billing;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Maintenance;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CarRental.Core.Bookings;

/// <summary>
/// Booking creation and lifecycle (D30, D31). Staff (Admin, Operations, Reception) book for any
/// customer; a renter books for their own customer record only (D14). Every change that can take a car
/// runs inside a transaction with the car row locked (D31).
/// </summary>
public partial class BookingService
{
    internal static readonly string[] StaffRoles = [AppRoles.Admin, AppRoles.Operations, AppRoles.Reception];

    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly BookingNotifications _notifications;
    private readonly AttachmentService _attachments;
    private readonly MaintenanceService _maintenance;
    private readonly UploadOptions _uploadOptions;
    private readonly CarStatusService _carStatus;
    private readonly Invoicing _invoicing;

    public BookingService(
        IDbContextFactory<AppDbContext> contextFactory,
        ICurrentUser currentUser,
        IClock clock,
        BookingNotifications notifications,
        AttachmentService attachments,
        MaintenanceService maintenance,
        IOptions<UploadOptions> uploadOptions,
        CarStatusService carStatus,
        Invoicing invoicing)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _clock = clock;
        _notifications = notifications;
        _attachments = attachments;
        _maintenance = maintenance;
        _uploadOptions = uploadOptions.Value;
        _carStatus = carStatus;
        _invoicing = invoicing;
    }

    public bool IsStaff => StaffRoles.Any(_currentUser.IsInRole);

    /// <summary>Price that would be saved for these dates and choices (no reservation, no lock).</summary>
    public async Task<Result<BookingQuoteDto>> QuoteAsync(int carId, DateTime pickupLocal, DateTime returnLocal, bool withDriver,
        bool withDelivery = false, bool withCollection = false)
    {
        var pickup = _clock.ToUtc(pickupLocal);
        var ret = _clock.ToUtc(returnLocal);
        if (pickup.IsFailure || ret.IsFailure)
        {
            return Result<BookingQuoteDto>.Failure(ClockErrors.InvalidLocalTime);
        }

        if (returnLocal <= pickupLocal)
        {
            return Result<BookingQuoteDto>.Failure(BookingErrors.ReturnNotAfterPickup);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var settings = await SettingsAsync(db);
        var car = await db.Cars.AsNoTracking()
            .Where(c => c.Id == carId)
            .Select(c => new { c.DailyPrice, c.Category!.DepositAmount })
            .SingleOrDefaultAsync();
        if (car is null)
        {
            return Result<BookingQuoteDto>.Failure(BookingErrors.CarNotFound);
        }

        if (withDriver && !settings.DriverEnabled)
        {
            return Result<BookingQuoteDto>.Failure(BookingErrors.DriverNotOffered);
        }

        if ((withDelivery || withCollection) && !settings.DeliveryEnabled)
        {
            return Result<BookingQuoteDto>.Failure(BookingErrors.DeliveryNotOffered);
        }

        var (deliveryFee, collectionFee) = TripFees(settings, withDelivery, withCollection);
        var days = BookingPricing.RentalDays(pickupLocal, returnLocal, settings.GraceMinutes);
        var quote = BookingPricing.Quote(days, car.DailyPrice, withDriver, settings.DriverDailyFee, settings.TaxPercent, deliveryFee + collectionFee);
        return new BookingQuoteDto(days, car.DailyPrice, withDriver ? settings.DriverDailyFee : 0m,
            quote.Subtotal, settings.TaxPercent, quote.TaxAmount, quote.TotalAmount, car.DepositAmount, deliveryFee, collectionFee);
    }

    /// <summary>The delivery and collection fees from the settings for the chosen trips (D66).</summary>
    internal static (decimal Delivery, decimal Collection) TripFees(RentalSettings settings, bool withDelivery, bool withCollection) =>
        settings.DeliveryEnabled
            ? (withDelivery ? settings.DeliveryFee : 0m, withCollection ? settings.CollectionFee : 0m)
            : (0m, 0m);

    /// <summary>D66: the trips need the service on and an address each.</summary>
    internal static void CheckTrips(List<Error> errors, RentalSettings settings, BookingRequestDto dto)
    {
        if ((dto.WithDelivery || dto.WithCollection) && !settings.DeliveryEnabled)
        {
            errors.Add(new Error(BookingErrors.DeliveryNotOffered, nameof(dto.WithDelivery)));
            return;
        }

        if (dto.WithDelivery && AddressError(dto.DeliveryAddress) is string deliveryError)
        {
            errors.Add(new Error(deliveryError, nameof(dto.DeliveryAddress)));
        }

        if (dto.WithCollection && AddressError(dto.CollectionAddress) is string collectionError)
        {
            errors.Add(new Error(collectionError, nameof(dto.CollectionAddress)));
        }
    }

    /// <summary>
    /// Creates a Pending booking (D30). Staff: for <see cref="BookingRequestDto.CustomerId"/>, exempt from
    /// the lead time and the pending limit. Renter: for their own customer record, online rules apply.
    /// </summary>
    public async Task<Result<BookingCreatedDto>> CreateAsync(BookingRequestDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var staff = IsStaff;
        if (!staff && !_currentUser.IsInRole(AppRoles.Customer))
        {
            return Result<BookingCreatedDto>.Failure(CommonErrors.Forbidden);
        }

        var pickup = _clock.ToUtc(dto.PickupLocal);
        var ret = _clock.ToUtc(dto.ReturnLocal);
        if (pickup.IsFailure || ret.IsFailure)
        {
            return Result<BookingCreatedDto>.Failure(ClockErrors.InvalidLocalTime);
        }

        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var settings = await SettingsAsync(db, cancellationToken);
        var now = _clock.UtcNow;

        var errors = BookingRules.CheckLimits(dto.PickupLocal, dto.ReturnLocal, pickup.Value, now,
            settings.MinRentalHours, settings.MinLeadTimeMinutes, online: !staff);
        if (dto.WithDriver && !settings.DriverEnabled)
        {
            errors.Add(new Error(BookingErrors.DriverNotOffered, nameof(dto.WithDriver)));
        }

        CheckTrips(errors, settings, dto);
        if (errors.Count > 0)
        {
            return Result<BookingCreatedDto>.Failure(errors);
        }

        var customer = staff
            ? await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == dto.CustomerId, cancellationToken)
            : await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.ApplicationUserId == _currentUser.UserId, cancellationToken);
        if (customer is null)
        {
            return staff
                ? Result<BookingCreatedDto>.Failure(BookingErrors.CustomerNotFound, nameof(dto.CustomerId))
                : Result<BookingCreatedDto>.Failure(BookingErrors.NoCustomerProfile);
        }

        var customerId = customer.Id;

        // D26: with the service on, a renter whose licence would block this rental gets a driver.
        var withDriver = dto.WithDriver || DriverRule.IsForced(settings.DriverEnabled,
            DriverRule.LicenseErrors(customer, DateOnly.FromDateTime(dto.PickupLocal), DateOnly.FromDateTime(dto.ReturnLocal), settings.MinRenterAge));

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var car = await CarAvailability.LockCarAsync(db, dto.CarId, cancellationToken);
        if (car is null)
        {
            return Result<BookingCreatedDto>.Failure(BookingErrors.CarNotFound, nameof(dto.CarId));
        }

        if (!CarAvailability.IsBookable(car))
        {
            return Result<BookingCreatedDto>.Failure(BookingErrors.CarNotBookable, nameof(dto.CarId));
        }

        // D42: online renters may hold only a few Pending online requests at once; expired requests and
        // bookings made by staff do not count (staff bookings are exempt).
        if (!staff)
        {
            var pending = await db.Bookings.CountAsync(
                b => b.CustomerId == customerId && b.Source == BookingSource.Website && b.Status == BookingStatus.Pending
                    && (b.ExpiresAt == null || b.ExpiresAt > now),
                cancellationToken);
            if (pending >= settings.MaxPendingPerCustomer)
            {
                return Result<BookingCreatedDto>.Failure(BookingErrors.TooManyPending);
            }
        }

        if (await CarAvailability.HasConflictAsync(db, car.Id, pickup.Value, ret.Value, settings.TurnaroundMinutes, now, cancellationToken: cancellationToken))
        {
            return Result<BookingCreatedDto>.Failure(BookingErrors.CarNotAvailable);
        }

        var deposit = await db.CarCategories.Where(c => c.Id == car.CategoryId).Select(c => c.DepositAmount).SingleAsync(cancellationToken);
        var days = BookingPricing.RentalDays(dto.PickupLocal, dto.ReturnLocal, settings.GraceMinutes);
        var (deliveryFee, collectionFee) = TripFees(settings, dto.WithDelivery, dto.WithCollection);
        var quote = BookingPricing.Quote(days, car.DailyPrice, withDriver, settings.DriverDailyFee, settings.TaxPercent, deliveryFee + collectionFee);

        var booking = new Booking
        {
            CustomerId = customerId,
            CarId = car.Id,
            PickupDate = pickup.Value,
            ReturnDate = ret.Value,
            DailyPrice = car.DailyPrice,
            WithDriver = withDriver,
            DriverDailyFee = withDriver ? settings.DriverDailyFee : 0m,
            WithDelivery = dto.WithDelivery,
            DeliveryAddress = dto.WithDelivery ? dto.DeliveryAddress!.Trim() : null,
            DeliveryFee = deliveryFee,
            WithCollection = dto.WithCollection,
            CollectionAddress = dto.WithCollection ? dto.CollectionAddress!.Trim() : null,
            CollectionFee = collectionFee,
            RentalDays = days,
            Subtotal = quote.Subtotal,
            TaxPercent = settings.TaxPercent,
            TaxAmount = quote.TaxAmount,
            TotalAmount = quote.TotalAmount,
            DepositAmount = deposit,
            CancellationFeeMode = settings.CancellationFeeMode,
            CancellationFeeValue = settings.CancellationFeeValue,
            FreeCancellationHours = settings.FreeCancellationHours,
            CancellationFeeTaxable = settings.CancellationFeeTaxable,
            GraceMinutes = settings.GraceMinutes,
            LateFeePerHour = settings.LateFeePerHour,
            Status = BookingStatus.Pending,
            Source = staff ? BookingSource.Staff : BookingSource.Website,
            // D44: an online booking waiting for payment before confirmation expires if unpaid.
            ExpiresAt = !staff && settings.OnlinePaymentTiming == OnlinePaymentTiming.BeforeConfirmation
                ? now.AddMinutes(settings.PendingExpiryMinutes)
                : null,
            Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
        };
        var confirmNow = staff && dto.ConfirmNow;
        if (confirmNow)
        {
            // Same rules as ConfirmAsync; car lock, bookable and overlap were checked above.
            var ruleErrors = await ConfirmRuleErrorsAsync(db, booking, settings);
            if (ruleErrors.Count > 0)
            {
                return Result<BookingCreatedDto>.Failure(ruleErrors);
            }

            booking.Status = BookingStatus.Confirmed;
            booking.ConfirmedAt = now;
            booking.ExpiresAt = PaymentDeadline(settings, now, booking.PickupDate);
        }

        booking.Number = await BookingNumbers.NextAsync(db, _clock.Today.Year, cancellationToken);
        db.Bookings.Add(booking);
        await db.SaveChangesAsync(cancellationToken);

        if (confirmNow)
        {
            await _invoicing.IssueRentalAsync(db, booking); // D39: issued at confirmation
            await _notifications.ToRenterAsync(db, booking, NotificationTemplateKeys.BookingConfirmed);
        }

        // D33: the operations email commits with the booking.
        await _notifications.ToOperationsAsync(db, booking, NotificationTemplateKeys.BookingCreated);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (confirmNow)
        {
            await _carStatus.RefreshAsync(car.Id);
        }

        return new BookingCreatedDto(booking.Id, booking.Number);
    }

    /// <summary>After a committed change, brings the cars' display status up to date (D32).</summary>
    private async Task<Result> RefreshedAsync(Result result, params int[] carIds)
    {
        if (result.IsSuccess)
        {
            await _carStatus.RefreshAsync(carIds);
        }

        return result;
    }

    internal static Task<RentalSettings> SettingsAsync(AppDbContext db, CancellationToken cancellationToken = default) =>
        db.RentalSettings.AsNoTracking().SingleAsync(s => s.Id == RentalSettings.SingletonId, cancellationToken);
}
