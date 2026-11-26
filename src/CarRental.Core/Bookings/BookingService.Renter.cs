using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Bookings;

/// <summary>
/// Renter side (D1, D14, D48): public date search, the review before sending a request, and the
/// renter's own bookings. Customer methods always filter by the signed-in user's customer record.
/// </summary>
public partial class BookingService
{
    public const int SearchPageSize = 12;

    /// <summary>
    /// Public search (anonymous allowed): visible cars free for the dates, with the total for those dates.
    /// The online limits apply (lead time, minimum hours, 30-minute steps, D42). A hint only: sending the
    /// request decides under the car lock (D31).
    /// </summary>
    public async Task<Result<PagedResult<CarOfferDto>>> SearchAsync(string? categorySlug, DateTime pickupLocal, DateTime returnLocal, int page)
    {
        var pickup = _clock.ToUtc(pickupLocal);
        var ret = _clock.ToUtc(returnLocal);
        if (pickup.IsFailure || ret.IsFailure)
        {
            return Result<PagedResult<CarOfferDto>>.Failure(ClockErrors.InvalidLocalTime);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var settings = await SettingsAsync(db);
        var now = _clock.UtcNow;
        var errors = BookingRules.CheckLimits(pickupLocal, returnLocal, pickup.Value, now,
            settings.MinRentalHours, settings.MinLeadTimeMinutes, online: true);
        if (errors.Count > 0)
        {
            return Result<PagedResult<CarOfferDto>>.Failure(errors);
        }

        var busy = CarAvailability.Conflicting(db, pickup.Value, ret.Value, settings.TurnaroundMinutes, now);
        var query = db.Cars.AsNoTracking()
            .Where(c => c.IsActive && c.Status != CarStatus.OutOfService)
            .Where(c => !busy.Any(b => b.CarId == c.Id));
        if (!string.IsNullOrWhiteSpace(categorySlug))
        {
            var slug = categorySlug.Trim().ToLowerInvariant();
            query = query.Where(c => c.Category!.Slug == slug);
        }

        var cars = await query
            .OrderBy(c => c.DailyPrice).ThenBy(c => c.Make).ThenBy(c => c.Model).ThenBy(c => c.Id)
            .Select(PublicCar)
            .ToPagedResultAsync(new PageRequest(page, SearchPageSize));

        var days = BookingPricing.RentalDays(pickupLocal, returnLocal, settings.GraceMinutes);
        var offers = cars.Items
            .Select(car =>
            {
                var quote = BookingPricing.Quote(days, car.DailyPrice, false, 0m, settings.TaxPercent);
                return new CarOfferDto(car, days, quote.Subtotal, quote.TaxAmount, quote.TotalAmount);
            })
            .ToList();
        return new PagedResult<CarOfferDto>(offers, cars.TotalCount, cars.Page, cars.PageSize);
    }

    /// <summary>
    /// The booking page before sending (renter only): the car, dates, price and policy that would be
    /// saved, and the renter's license status (missing data does not block the request; confirmation
    /// checks it, D16). Fails with the same rules as sending, except the pending limit and the lock.
    /// </summary>
    public async Task<Result<BookingReviewDto>> ReviewAsync(int carId, DateTime pickupLocal, DateTime returnLocal, bool withDriver)
    {
        if (!_currentUser.IsInRole(AppRoles.Customer))
        {
            return Result<BookingReviewDto>.Failure(CommonErrors.Forbidden);
        }

        var pickup = _clock.ToUtc(pickupLocal);
        var ret = _clock.ToUtc(returnLocal);
        if (pickup.IsFailure || ret.IsFailure)
        {
            return Result<BookingReviewDto>.Failure(ClockErrors.InvalidLocalTime);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var settings = await SettingsAsync(db);
        var now = _clock.UtcNow;
        var errors = BookingRules.CheckLimits(pickupLocal, returnLocal, pickup.Value, now,
            settings.MinRentalHours, settings.MinLeadTimeMinutes, online: true);
        if (errors.Count > 0)
        {
            return Result<BookingReviewDto>.Failure(errors);
        }

        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.ApplicationUserId == _currentUser.UserId);
        if (customer is null)
        {
            return Result<BookingReviewDto>.Failure(BookingErrors.NoCustomerProfile);
        }

        var car = await db.Cars.AsNoTracking()
            .Where(c => c.Id == carId && c.IsActive && c.Status != CarStatus.OutOfService)
            .Select(PublicCar)
            .SingleOrDefaultAsync();
        if (car is null)
        {
            return Result<BookingReviewDto>.Failure(BookingErrors.CarNotBookable);
        }

        if (await CarAvailability.HasConflictAsync(db, carId, pickup.Value, ret.Value, settings.TurnaroundMinutes, now))
        {
            return Result<BookingReviewDto>.Failure(BookingErrors.CarNotAvailable);
        }

        var driver = withDriver && settings.DriverEnabled;
        var days = BookingPricing.RentalDays(pickupLocal, returnLocal, settings.GraceMinutes);
        var quote = BookingPricing.Quote(days, car.DailyPrice, driver, settings.DriverDailyFee, settings.TaxPercent);
        var license = CustomerLicense.Status(customer.NationalId, customer.LicenseNumber, customer.LicenseExpiry, customer.DateOfBirth,
            _clock.Today, settings.MinRenterAge);

        return new BookingReviewDto(
            car,
            pickup.Value,
            ret.Value,
            new BookingQuoteDto(days, car.DailyPrice, driver ? settings.DriverDailyFee : 0m, quote.Subtotal,
                settings.TaxPercent, quote.TaxAmount, quote.TotalAmount, car.DepositAmount),
            settings.DriverEnabled,
            settings.DriverDailyFee,
            new CancellationPolicyDto(settings.CancellationFeeMode, settings.CancellationFeeValue, settings.FreeCancellationHours,
                settings.CancellationFeeTaxable, settings.TaxPercent),
            license,
            settings.OnlinePaymentTiming == OnlinePaymentTiming.BeforeConfirmation,
            settings.PendingExpiryMinutes);
    }

    /// <summary>The signed-in renter's bookings, newest pickup first (D14). Nobody else's, ever.</summary>
    public async Task<Result<IReadOnlyList<MyBookingDto>>> MyBookingsAsync()
    {
        if (!_currentUser.IsInRole(AppRoles.Customer) || _currentUser.UserId is not int userId)
        {
            return Result<IReadOnlyList<MyBookingDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var now = _clock.UtcNow;
        var rows = await db.Bookings.AsNoTracking()
            .Where(b => b.Customer!.ApplicationUserId == userId)
            .OrderByDescending(b => b.PickupDate).ThenByDescending(b => b.Id)
            .Select(b => new
            {
                b.Id,
                b.Number,
                b.Status,
                b.ExpiresAt,
                CarName = b.Car!.Make + " " + b.Car.Model + " " + b.Car.Year,
                Thumbnail = b.Car.Images.Where(i => i.IsPrimary).Select(i => i.ThumbnailPath).FirstOrDefault(),
                b.PickupDate,
                b.ReturnDate,
                b.RentalDays,
                b.WithDriver,
                b.Subtotal,
                b.TaxAmount,
                b.TotalAmount,
                b.DepositAmount,
                b.CancellationFeeMode,
                b.CancellationFeeValue,
                b.FreeCancellationHours,
                b.CancellationFeeTaxable,
                b.TaxPercent,
                b.CancelledAt,
                b.CancellationFeeAmount,
                b.CancellationFeeTax,
                b.RowVersion,
            })
            .ToListAsync();

        return rows.Select(b => new MyBookingDto(
                b.Id,
                b.Number,
                b.Status,
                b.Status is BookingStatus.Pending or BookingStatus.Confirmed && b.ExpiresAt <= now,
                b.CarName,
                b.Thumbnail,
                b.PickupDate,
                b.ReturnDate,
                b.RentalDays,
                b.WithDriver,
                b.Subtotal,
                b.TaxAmount,
                b.TotalAmount,
                b.DepositAmount,
                new CancellationPolicyDto(b.CancellationFeeMode, b.CancellationFeeValue, b.FreeCancellationHours, b.CancellationFeeTaxable, b.TaxPercent),
                b.ExpiresAt,
                b.CancelledAt,
                b.CancellationFeeAmount is null ? null : b.CancellationFeeAmount + (b.CancellationFeeTax ?? 0m),
                // D24: Pending any time; Confirmed until pickup time.
                b.Status == BookingStatus.Pending || (b.Status == BookingStatus.Confirmed && now < b.PickupDate),
                b.RowVersion))
            .ToList();
    }

    private static readonly System.Linq.Expressions.Expression<Func<Car, PublicCarDto>> PublicCar = c => new PublicCarDto(
        c.Id,
        c.Make,
        c.Model,
        c.Year,
        c.Category!.NameAr,
        c.Category.NameEn,
        c.DailyPrice,
        c.Category.DepositAmount,
        c.Images.Where(i => i.IsPrimary).Select(i => i.ThumbnailPath).FirstOrDefault());
}
