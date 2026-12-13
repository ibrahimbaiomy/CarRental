using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Bookings;

/// <summary>The date picker's day states for one car (D65).</summary>
public partial class BookingService
{
    /// <summary>
    /// Day states of a car from <paramref name="fromLocal"/> to <paramref name="toLocal"/> (company-local days, at
    /// most <see cref="CarCalendar.MaxDays"/>; a longer range is cut). Staff see every car and only past days are
    /// disabled; <paramref name="excludeBookingId"/> leaves out the booking being extended. Everyone else (renters and
    /// visitors on <c>/book</c>, D67) sees visible cars only (D32), and days before the lead time are disabled too (D42). Busy periods follow D31 with the
    /// turnaround (D31). A hint: sending decides under the lock.
    /// </summary>
    public async Task<Result<IReadOnlyDictionary<DateOnly, CalendarDayState>>> CarCalendarAsync(
        int carId,
        DateOnly fromLocal,
        DateOnly toLocal,
        int excludeBookingId = 0)
    {
        var staff = IsStaff;
        await using var db = await _contextFactory.CreateDbContextAsync();
        var cars = db.Cars.AsNoTracking().Where(c => c.Id == carId);
        if (!staff)
        {
            cars = cars.Where(c => c.IsActive && c.Status != CarStatus.OutOfService);
        }

        if (!await cars.AnyAsync())
        {
            return Result<IReadOnlyDictionary<DateOnly, CalendarDayState>>.Failure(BookingErrors.CarNotBookable);
        }

        if (toLocal < fromLocal)
        {
            (fromLocal, toLocal) = (toLocal, fromLocal);
        }

        if (toLocal.DayNumber - fromLocal.DayNumber >= CarCalendar.MaxDays)
        {
            toLocal = fromLocal.AddDays(CarCalendar.MaxDays - 1);
        }

        var settings = await SettingsAsync(db);
        var now = _clock.UtcNow;
        var start = _clock.ToUtc(fromLocal.ToDateTime(TimeOnly.MinValue));
        var end = _clock.ToUtc(toLocal.AddDays(1).ToDateTime(TimeOnly.MinValue));
        if (start.IsFailure || end.IsFailure)
        {
            return Result<IReadOnlyDictionary<DateOnly, CalendarDayState>>.Failure(ClockErrors.InvalidLocalTime);
        }

        var busy = end.Value <= now
            ? []
            : (await CarAvailability.BusyPeriodsAsync(db, carId, now, end.Value, settings.TurnaroundMinutes, start.Value,
                    staff ? excludeBookingId : 0))
                .Select(p => (_clock.ToLocal(p.From).DateTime, _clock.ToLocal(p.To).DateTime))
                .ToList();

        var firstSelectable = staff ? _clock.Today : FirstOnlineDay(settings);

        return Result<IReadOnlyDictionary<DateOnly, CalendarDayState>>.Success(CarCalendar.Days(busy, fromLocal, toLocal, firstSelectable));
    }

    /// <summary>
    /// What the date pickers disable for the current user (D42, D65), anonymous allowed: pickups inside the online
    /// lead time (visitors and renters; staff are exempt, so 0 for them) and returns that make the rental shorter
    /// than <c>MinRentalHours</c>. The pickers add the company-local now (IClock) themselves. A hint only: sending
    /// checks every limit again (<see cref="BookingRules.CheckLimits"/>).
    /// </summary>
    public async Task<BookingTimeLimitsDto> TimeLimitsAsync()
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var settings = await SettingsAsync(db);
        return new BookingTimeLimitsDto(IsStaff ? 0 : settings.MinLeadTimeMinutes, settings.MinRentalHours);
    }

    private DateOnly FirstOnlineDay(Settings.RentalSettings settings) =>
        DateOnly.FromDateTime(_clock.ToLocal(_clock.UtcNow.AddMinutes(settings.MinLeadTimeMinutes)).DateTime);
}
