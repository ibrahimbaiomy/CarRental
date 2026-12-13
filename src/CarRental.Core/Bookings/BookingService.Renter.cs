using CarRental.Core.Billing;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Bookings;

/// <summary>
/// Renter side (D64, D67, D14, D48): public date search, the review before sending a request, and the
/// renter's own bookings. Customer methods always filter by the signed-in user's customer record.
/// </summary>
public partial class BookingService
{
    public const int SearchPageSize = 12;

    /// <summary>How far ahead the booking page shows the car's busy periods.</summary>
    public const int BusyPeriodDays = 60;

    /// <summary>
    /// Public car search (anonymous allowed, D64): visible cars (active, not OutOfService, D32) matching the
    /// optional filters, cheapest first. Without dates every visible car is listed with its daily price.
    /// With both dates only cars free for them are listed, with the total for that period, and the online
    /// limits apply (lead time, minimum hours, 30-minute steps, D42). One date alone is refused. A hint
    /// only: sending the request decides under the car lock (D31).
    /// </summary>
    public async Task<Result<PagedResult<CarOfferDto>>> SearchAsync(CarSearchDto filter)
    {
        if (filter.PickupLocal is null != filter.ReturnLocal is null)
        {
            return Result<PagedResult<CarOfferDto>>.Failure(BookingErrors.DatesIncomplete);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var settings = await SettingsAsync(db);
        var query = await FilteredAsync(db, filter);

        int? days = null;
        if (filter.PickupLocal is DateTime pickupLocal && filter.ReturnLocal is DateTime returnLocal)
        {
            var pickup = _clock.ToUtc(pickupLocal);
            var ret = _clock.ToUtc(returnLocal);
            if (pickup.IsFailure || ret.IsFailure)
            {
                return Result<PagedResult<CarOfferDto>>.Failure(ClockErrors.InvalidLocalTime);
            }

            var now = _clock.UtcNow;
            var errors = BookingRules.CheckLimits(pickupLocal, returnLocal, pickup.Value, now,
                settings.MinRentalHours, settings.MinLeadTimeMinutes, online: true);
            if (errors.Count > 0)
            {
                return Result<PagedResult<CarOfferDto>>.Failure(errors);
            }

            query = query.WhereFree(db, pickup.Value, ret.Value, settings.TurnaroundMinutes, now);
            days = BookingPricing.RentalDays(pickupLocal, returnLocal, settings.GraceMinutes);
        }

        // The renter's choice (D64); equal prices show the newest car first.
        var ordered = filter.Sort switch
        {
            CarSearchSort.PriceHighToLow => query.OrderByDescending(c => c.DailyPrice).ThenByDescending(c => c.CreatedAt),
            CarSearchSort.Newest => query.OrderByDescending(c => c.CreatedAt),
            _ => query.OrderBy(c => c.DailyPrice).ThenByDescending(c => c.CreatedAt),
        };
        var cars = await ordered.ThenByDescending(c => c.Id)
            .Select(PublicCar)
            .ToPagedResultAsync(new PageRequest(filter.Page, SearchPageSize));

        var offers = cars.Items
            .Select(car =>
            {
                if (days is not int d)
                {
                    return new CarOfferDto(car, null, null, null, null);
                }

                var quote = BookingPricing.Quote(d, car.DailyPrice, false, 0m, settings.TaxPercent);
                return new CarOfferDto(car, d, quote.Subtotal, quote.TaxAmount, quote.TotalAmount);
            })
            .ToList();
        return new PagedResult<CarOfferDto>(offers, cars.TotalCount, cars.Page, cars.PageSize);
    }

    /// <summary>
    /// The booking page before sending (anonymous allowed, D67: only sending needs a renter): the car, its busy periods for the next
    /// <see cref="BusyPeriodDays"/> days, the policy that would be saved and the renter's license status
    /// (missing data does not block the request; confirmation checks it, D16). The dates are optional and
    /// editable: when both are given, they are checked with the same rules as sending (except the pending
    /// limit and the lock) and, if they pass, priced. Date problems come back in
    /// <see cref="BookingReviewDto.DateErrors"/> so the page stays; only a missing profile or a car that
    /// cannot be booked at all fails the call. Visitors and staff get no licence status and no forced driver
    /// (the licence is checked when a renter sends, D16).
    /// </summary>
    public async Task<Result<BookingReviewDto>> ReviewAsync(int carId, DateTime? pickupLocal, DateTime? returnLocal, bool withDriver,
        bool withDelivery = false, bool withCollection = false)
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        Customer? customer = null;
        if (_currentUser.IsInRole(AppRoles.Customer))
        {
            customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.ApplicationUserId == _currentUser.UserId);
            if (customer is null)
            {
                return Result<BookingReviewDto>.Failure(BookingErrors.NoCustomerProfile);
            }
        }

        var car = await db.Cars.AsNoTracking()
            .Where(c => c.Id == carId && c.IsActive && c.Status != CarStatus.OutOfService)
            .Select(PublicCar)
            .SingleOrDefaultAsync();
        if (car is null)
        {
            return Result<BookingReviewDto>.Failure(BookingErrors.CarNotBookable);
        }

        var settings = await SettingsAsync(db);
        var now = _clock.UtcNow;
        var busy = (await CarAvailability.BusyPeriodsAsync(db, carId, now, now.AddDays(BusyPeriodDays), settings.TurnaroundMinutes))
            .Select(p => new BusyPeriodDto(_clock.ToLocal(p.From).DateTime, _clock.ToLocal(p.To).DateTime))
            .ToList();

        // D16: forced when the licence would block these dates (today's when none are chosen yet).
        var driverForced = customer is not null && DriverRule.IsForced(settings.DriverEnabled, DriverRule.LicenseErrors(customer,
            pickupLocal is DateTime chosenPickup ? DateOnly.FromDateTime(chosenPickup) : _clock.Today,
            returnLocal is DateTime chosenReturn ? DateOnly.FromDateTime(chosenReturn) : _clock.Today,
            settings.MinRenterAge));
        var driver = (withDriver || driverForced) && settings.DriverEnabled;
        IReadOnlyList<Error> dateErrors = [];
        BookingQuoteDto? quote = null;
        if (pickupLocal is null != returnLocal is null)
        {
            dateErrors = [new Error(BookingErrors.DatesIncomplete)];
        }
        else if (pickupLocal is DateTime pl && returnLocal is DateTime rl)
        {
            var pickup = _clock.ToUtc(pl);
            var ret = _clock.ToUtc(rl);
            if (pickup.IsFailure || ret.IsFailure)
            {
                dateErrors = [new Error(ClockErrors.InvalidLocalTime)];
            }
            else
            {
                var errors = BookingRules.CheckLimits(pl, rl, pickup.Value, now,
                    settings.MinRentalHours, settings.MinLeadTimeMinutes, online: true);
                if (errors.Count == 0
                    && await CarAvailability.HasConflictAsync(db, carId, pickup.Value, ret.Value, settings.TurnaroundMinutes, now))
                {
                    errors.Add(new Error(BookingErrors.CarNotAvailable));
                }

                dateErrors = errors;
                if (errors.Count == 0)
                {
                    var days = BookingPricing.RentalDays(pl, rl, settings.GraceMinutes);
                    var (deliveryFee, collectionFee) = TripFees(settings, withDelivery, withCollection);
                    var amounts = BookingPricing.Quote(days, car.DailyPrice, driver, settings.DriverDailyFee, settings.TaxPercent,
                        deliveryFee + collectionFee);
                    quote = new BookingQuoteDto(days, car.DailyPrice, driver ? settings.DriverDailyFee : 0m, amounts.Subtotal,
                        settings.TaxPercent, amounts.TaxAmount, amounts.TotalAmount, car.DepositAmount, deliveryFee, collectionFee);
                }
            }
        }

        var photos = await db.CarImages.AsNoTracking()
            .Where(i => i.CarId == carId)
            .OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder).ThenBy(i => i.Id)
            .Select(i => new CarPhotoDto(i.Path, i.ThumbnailPath))
            .ToListAsync();

        var license = customer is null
            ? null
            : CustomerLicense.Status(customer.NationalId, customer.LicenseNumber, customer.LicenseExpiry, customer.DateOfBirth,
                _clock.Today, settings.MinRenterAge);

        return new BookingReviewDto(
            car,
            quote,
            dateErrors,
            busy,
            settings.DriverEnabled,
            driverForced,
            settings.DriverDailyFee,
            new CancellationPolicyDto(settings.CancellationFeeMode, settings.CancellationFeeValue, settings.FreeCancellationHours,
                settings.CancellationFeeTaxable, settings.TaxPercent),
            license,
            settings.OnlinePaymentTiming == OnlinePaymentTiming.BeforeConfirmation,
            settings.PendingExpiryMinutes,
            new DeliveryOfferDto(settings.DeliveryEnabled, settings.DeliveryFee, settings.CollectionFee),
            photos,
            new BookingTermsDto(settings.ConfirmationMode, settings.OnlinePaymentTiming, settings.OnlinePaymentAmount,
                settings.AdvancePercent, settings.CompanyPhone, RentalTerms.For(settings, car.DepositAmount)));
    }

    /// <summary>
    /// Visible cars (D32) narrowed by the search filters. Text filters match whole values (trimmed, case as
    /// the database collation, case-insensitive by default); list filters match any of their values.
    /// </summary>
    private static async Task<IQueryable<Car>> FilteredAsync(AppDbContext db, CarSearchDto filter)
    {
        var query = CarCatalogService.Visible(db);

        var slugs = CarCatalogService.Clean(filter.Categories).Select(s => s.ToLowerInvariant()).ToList();
        if (slugs.Count > 0)
        {
            query = query.Where(c => slugs.Contains(c.Category!.Slug));
        }

        var makes = CarCatalogService.Clean(filter.Makes);
        if (makes.Count > 0)
        {
            query = query.Where(c => makes.Contains(c.Make));
        }

        // A model left over from a make that is no longer selected is dropped, not matched.
        var models = await CarCatalogService.KeepModelsOfMakesAsync(db, makes, CarCatalogService.Clean(filter.Models));
        if (models.Count > 0)
        {
            query = query.Where(c => models.Contains(c.Model));
        }

        if (filter.Color is CarColor color)
        {
            query = query.Where(c => c.Color == color);
        }

        if (filter.YearFrom is int yearFrom)
        {
            query = query.Where(c => c.Year >= yearFrom);
        }

        if (filter.YearTo is int yearTo)
        {
            query = query.Where(c => c.Year <= yearTo);
        }

        if (filter.MileageFrom is int mileageFrom)
        {
            query = query.Where(c => c.Mileage >= mileageFrom);
        }

        if (filter.MileageTo is int mileageTo)
        {
            query = query.Where(c => c.Mileage <= mileageTo);
        }

        if (filter.PriceFrom is decimal priceFrom)
        {
            query = query.Where(c => c.DailyPrice >= priceFrom);
        }

        if (filter.PriceTo is decimal priceTo)
        {
            query = query.Where(c => c.DailyPrice <= priceTo);
        }

        return query;
    }

    /// <summary>
    /// One page of the signed-in renter's bookings, newest request first unless sorted (D14, D69). Nobody else's, ever.
    /// </summary>
    public async Task<Result<PagedResult<MyBookingDto>>> MyBookingsAsync(PageRequest? page = null)
    {
        if (!_currentUser.IsInRole(AppRoles.Customer) || _currentUser.UserId is not int userId)
        {
            return Result<PagedResult<MyBookingDto>>.Failure(CommonErrors.Forbidden);
        }

        page ??= new PageRequest();
        await using var db = await _contextFactory.CreateDbContextAsync();
        var now = _clock.UtcNow;
        var mine = db.Bookings.AsNoTracking().Where(b => b.Customer!.ApplicationUserId == userId);
        var total = await mine.CountAsync();
        var rows = await MySort.Apply(mine, page)
            .Skip(page.Skip).Take(page.SafePageSize)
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
                DeliveryAddress = b.WithDelivery ? b.DeliveryAddress : null,
                CollectionAddress = b.WithCollection ? b.CollectionAddress : null,
            })
            .ToListAsync();

        var onlineDue = await OnlinePaymentDueAsync(db, rows.Where(b => b.Status is BookingStatus.Pending or BookingStatus.Confirmed).Select(b => b.Id).ToList(), now);
        var items = rows.Select(b => new MyBookingDto(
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
                b.RowVersion,
                onlineDue.GetValueOrDefault(b.Id),
                b.DeliveryAddress,
                b.CollectionAddress))
            .ToList();
        var key = MySort.Resolve(page.Sort);
        return new PagedResult<MyBookingDto>(items, total, page.SafePage, page.SafePageSize, key, key is not null && page.Descending);
    }

    /// <summary>Sort choices of the renter's bookings (D69); newest request first by default (UI guidelines §5).</summary>
    public static SortMap<Booking> MySort { get; } =
        new SortMap<Booking>(q => q.OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id), q => q.ThenByDescending(b => b.Id))
            .Add("pickup", b => b.PickupDate);

    /// <summary>What each booking can pay online now (D23, D44; <c>OnlinePaymentService.OnlineAmountDue</c>); absent = 0.</summary>
    private static async Task<Dictionary<int, decimal>> OnlinePaymentDueAsync(AppDbContext db, IReadOnlyList<int> bookingIds, DateTimeOffset now)
    {
        var settings = await SettingsAsync(db);
        if (bookingIds.Count == 0 || settings.OnlinePaymentTiming == OnlinePaymentTiming.None)
        {
            return [];
        }

        var bookings = await db.Bookings.AsNoTracking().Where(b => bookingIds.Contains(b.Id)).ToListAsync();
        var invoices = await db.Invoices.AsNoTracking().Where(i => bookingIds.Contains(i.BookingId) && i.Status != InvoiceStatus.Void).ToListAsync();
        var payments = await db.Payments.AsNoTracking().Where(p => bookingIds.Contains(p.BookingId)).ToListAsync();
        var due = new Dictionary<int, decimal>();
        foreach (var booking in bookings)
        {
            var current = invoices.Where(i => i.BookingId == booking.Id).MaxBy(i => i.Id);
            var money = Invoicing.Money(booking, current, payments.Where(p => p.BookingId == booking.Id).ToList());
            var amount = OnlinePaymentService.OnlineAmountDue(settings, booking, money, now);
            if (amount > 0m)
            {
                due[booking.Id] = amount;
            }
        }

        return due;
    }

    private static readonly System.Linq.Expressions.Expression<Func<Car, PublicCarDto>> PublicCar = CarCatalogService.PublicCar;
}
