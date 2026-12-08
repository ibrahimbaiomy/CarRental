using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Bookings;

/// <summary>Staff booking queries: list, details with the allowed actions, free cars for dates.</summary>
public partial class BookingService
{
    /// <summary>All staff see bookings (Accountant read-only); actions are for <see cref="IsStaff"/> roles.</summary>
    public bool CanView => IsStaff || _currentUser.IsInRole(AppRoles.Accountant);

    public async Task<Result<PagedResult<BookingListDto>>> ListAsync(BookingFilterDto filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!CanView)
        {
            return Result<PagedResult<BookingListDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var now = _clock.UtcNow;
        var query = db.Bookings.AsNoTracking();

        if (filter.Status is { } status)
        {
            query = query.Where(b => b.Status == status);
        }

        if (filter.PickupFrom is { } from)
        {
            var start = _clock.GetUtcRange(from).StartUtc;
            query = query.Where(b => b.PickupDate >= start);
        }

        if (filter.PickupTo is { } to)
        {
            var end = _clock.GetUtcRange(to).EndUtc;
            query = query.Where(b => b.PickupDate < end);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            var plate = Car.NormalizePlate(term);
            var phone = Customers.Customer.NormalizePhone(term);
            var key = ArabicSearch.Normalize(term); // D68
            query = query.Where(b =>
                b.Number.Contains(term)
                || b.Customer!.SearchName.Contains(key)
                || (phone.Length >= 3 && b.Customer!.Phone.Replace(" ", string.Empty).Replace("-", string.Empty).Contains(phone))
                || (plate.Length >= 2 && b.Car!.NormalizedPlate.Contains(plate)));
        }

        return await ListSort.PageAsync(query, filter.Page, b => new BookingListDto(
                b.Id,
                b.Number,
                b.Status,
                (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed) && b.ExpiresAt != null && b.ExpiresAt <= now,
                b.Source,
                b.Customer!.FullName,
                b.Customer.Phone,
                b.Car!.Make + " " + b.Car.Model,
                b.Car.PlateNumber,
                b.PickupDate,
                b.ReturnDate,
                b.TotalAmount));
    }

    /// <summary>Sortable columns of the bookings list (D69); newest created first by default (UI guidelines §5).</summary>
    public static SortMap<Booking> ListSort { get; } =
        new SortMap<Booking>(q => q.OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id), q => q.ThenByDescending(b => b.Id))
            .Add("number", b => b.Number)
            .Add("customer", b => b.Customer!.FullName)
            .Add("car", b => b.Car!.Make + " " + b.Car.Model)
            .Add("pickup", b => b.PickupDate)
            .Add("return", b => b.ReturnDate)
            .Add("total", b => b.TotalAmount)
            .Add("status", b => b.Status);

    public async Task<Result<BookingDetailsDto>> GetAsync(int bookingId)
    {
        if (!CanView)
        {
            return Result<BookingDetailsDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var details = await DetailsQuery(db, _clock.UtcNow).SingleOrDefaultAsync(d => d.Id == bookingId);
        if (details is null)
        {
            return Result<BookingDetailsDto>.Failure(CommonErrors.NotFound);
        }

        var settings = await SettingsAsync(db);
        return WithActions(details, StaffActions(details, settings, _clock.UtcNow), await HandoversAsync(db, bookingId));
    }

    /// <summary>
    /// Cars that are bookable (active, not out of service) and free for these dates including the
    /// turnaround, for the create and reassign pickers. A hint only: the choice is checked again under the
    /// car lock (D31). <paramref name="excludeBookingId"/> leaves the booking being reassigned out.
    /// </summary>
    public async Task<Result<IReadOnlyList<AvailableCarDto>>> AvailableCarsAsync(DateTime pickupLocal, DateTime returnLocal, int excludeBookingId = 0)
    {
        if (!IsStaff)
        {
            return Result<IReadOnlyList<AvailableCarDto>>.Failure(CommonErrors.Forbidden);
        }

        var pickup = _clock.ToUtc(pickupLocal);
        var ret = _clock.ToUtc(returnLocal);
        if (pickup.IsFailure || ret.IsFailure)
        {
            return Result<IReadOnlyList<AvailableCarDto>>.Failure(ClockErrors.InvalidLocalTime);
        }

        if (returnLocal <= pickupLocal)
        {
            return Result<IReadOnlyList<AvailableCarDto>>.Failure(BookingErrors.ReturnNotAfterPickup);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var settings = await SettingsAsync(db);
        var cars = await db.Cars.AsNoTracking()
            .Where(c => c.IsActive && c.Status != CarStatus.OutOfService)
            .WhereFree(db, pickup.Value, ret.Value, settings.TurnaroundMinutes, _clock.UtcNow, excludeBookingId)
            .OrderBy(c => c.Make).ThenBy(c => c.Model).ThenBy(c => c.PlateNumber)
            .Select(c => new AvailableCarDto(c.Id, c.Make, c.Model, c.Year, c.PlateNumber,
                c.Category!.NameAr, c.Category.NameEn, c.DailyPrice, c.Category.DepositAmount))
            .ToListAsync();

        return cars;
    }

    public async Task<BookingFormOptionsDto> FormOptionsAsync()
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var settings = await SettingsAsync(db);
        return new BookingFormOptionsDto(settings.DriverEnabled, settings.DriverDailyFee, BookingRules.TimeStepMinutes,
            settings.DeliveryEnabled, settings.DeliveryFee, settings.CollectionFee);
    }

    /// <summary>Staff actions by status and time (D24, D28, D30, D43, D45); none for Accountant.</summary>
    private BookingActionsDto StaffActions(BookingDetailsDto b, RentalSettings settings, DateTimeOffset now)
    {
        if (!IsStaff)
        {
            return BookingActionsDto.None;
        }

        var confirmable = b.Status == BookingStatus.Pending
            ? !b.IsLapsed || b.PickupDate > now
            : b.Status == BookingStatus.Expired && b.PickupDate > now;
        var open = b.Status is BookingStatus.Pending or BookingStatus.Confirmed;
        return new BookingActionsDto(
            Confirm: confirmable,
            Cancel: open,
            NoShow: b.Status == BookingStatus.Confirmed && now >= b.PickupDate.AddMinutes(b.GraceMinutes),
            Extend: b.Status is BookingStatus.Confirmed or BookingStatus.PickedUp,
            Reassign: open,
            Pickup: b.Status == BookingStatus.Confirmed && !b.IsLapsed && _clock.Today >= LocalDay(b.PickupDate),
            Return: b.Status == BookingStatus.PickedUp,
            Deadline: open && b.ExpiresAt is not null && !b.IsLapsed, // D51: extend or waive while it still runs
            EditDeliveryAddress: b.WithDelivery && open, // D66: until pickup
            EditCollectionAddress: b.WithCollection && (open || b.Status == BookingStatus.PickedUp)); // D66: until return
    }

    private static BookingDetailsDto WithActions(BookingDetailsDto d, BookingActionsDto actions, IReadOnlyList<Handovers.HandoverDto> handovers) => new()
    {
        Id = d.Id, Number = d.Number, Status = d.Status, ExpiredFromStatus = d.ExpiredFromStatus, IsLapsed = d.IsLapsed,
        Source = d.Source, CustomerId = d.CustomerId, CustomerName = d.CustomerName, CustomerPhone = d.CustomerPhone,
        CustomerEmail = d.CustomerEmail, CarId = d.CarId, CarName = d.CarName, PlateNumber = d.PlateNumber,
        PickupDate = d.PickupDate, ReturnDate = d.ReturnDate, RentalDays = d.RentalDays, DailyPrice = d.DailyPrice,
        WithDriver = d.WithDriver, DriverDailyFee = d.DriverDailyFee,
        WithDelivery = d.WithDelivery, DeliveryAddress = d.DeliveryAddress, DeliveryFee = d.DeliveryFee,
        WithCollection = d.WithCollection, CollectionAddress = d.CollectionAddress, CollectionFee = d.CollectionFee, Subtotal = d.Subtotal, TaxPercent = d.TaxPercent,
        TaxAmount = d.TaxAmount, TotalAmount = d.TotalAmount, DepositAmount = d.DepositAmount,
        CancellationFeeMode = d.CancellationFeeMode, CancellationFeeValue = d.CancellationFeeValue,
        FreeCancellationHours = d.FreeCancellationHours, CancellationFeeTaxable = d.CancellationFeeTaxable,
        ExpiresAt = d.ExpiresAt, ConfirmedAt = d.ConfirmedAt, CancelledAt = d.CancelledAt,
        CancellationReason = d.CancellationReason, CancellationFeeAmount = d.CancellationFeeAmount,
        CancellationFeeTax = d.CancellationFeeTax, Notes = d.Notes, CreatedAt = d.CreatedAt, RowVersion = d.RowVersion,
        CarMileage = d.CarMileage, GraceMinutes = d.GraceMinutes, LateHours = d.LateHours, LateFeeAmount = d.LateFeeAmount, Handovers = handovers,
        Actions = actions,
    };

    private static IQueryable<BookingDetailsDto> DetailsQuery(AppDbContext db, DateTimeOffset now) =>
        db.Bookings.AsNoTracking().Select(b => new BookingDetailsDto
        {
            Id = b.Id,
            Number = b.Number,
            Status = b.Status,
            ExpiredFromStatus = b.ExpiredFromStatus,
            IsLapsed = (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed) && b.ExpiresAt != null && b.ExpiresAt <= now,
            Source = b.Source,
            CustomerId = b.CustomerId,
            CustomerName = b.Customer!.FullName,
            CustomerPhone = b.Customer.Phone,
            CustomerEmail = b.Customer.Email,
            CarId = b.CarId,
            CarName = b.Car!.Make + " " + b.Car.Model + " " + b.Car.Year,
            PlateNumber = b.Car.PlateNumber,
            PickupDate = b.PickupDate,
            ReturnDate = b.ReturnDate,
            RentalDays = b.RentalDays,
            DailyPrice = b.DailyPrice,
            WithDriver = b.WithDriver,
            DriverDailyFee = b.DriverDailyFee,
            WithDelivery = b.WithDelivery,
            DeliveryAddress = b.DeliveryAddress,
            DeliveryFee = b.DeliveryFee,
            WithCollection = b.WithCollection,
            CollectionAddress = b.CollectionAddress,
            CollectionFee = b.CollectionFee,
            Subtotal = b.Subtotal,
            TaxPercent = b.TaxPercent,
            TaxAmount = b.TaxAmount,
            TotalAmount = b.TotalAmount,
            DepositAmount = b.DepositAmount,
            CancellationFeeMode = b.CancellationFeeMode,
            CancellationFeeValue = b.CancellationFeeValue,
            FreeCancellationHours = b.FreeCancellationHours,
            CancellationFeeTaxable = b.CancellationFeeTaxable,
            ExpiresAt = b.ExpiresAt,
            ConfirmedAt = b.ConfirmedAt,
            CancelledAt = b.CancelledAt,
            CancellationReason = b.CancellationReason,
            CancellationFeeAmount = b.CancellationFeeAmount,
            CancellationFeeTax = b.CancellationFeeTax,
            Notes = b.Notes,
            CarMileage = b.Car.Mileage,
            GraceMinutes = b.GraceMinutes,
            LateHours = b.LateHours,
            LateFeeAmount = b.LateFeeAmount,
            CreatedAt = b.CreatedAt,
            RowVersion = b.RowVersion,
        });
}
