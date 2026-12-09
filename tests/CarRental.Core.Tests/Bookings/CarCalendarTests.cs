using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Bookings;

/// <summary>Day states for the date picker (D65): from the D31 busy periods with the turnaround (D41).</summary>
public class CarCalendarTests : IClassFixture<BookingFixture>
{
    private static readonly DateOnly Day = new(2027, 3, 10);
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public CarCalendarTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    private static DateTime At(int day, int hour, int minute = 0) => Day.AddDays(day).ToDateTime(new TimeOnly(hour, minute));

    [Fact]
    public void A_period_makes_its_inner_days_unavailable_and_its_edge_days_partly_busy()
    {
        var days = CarCalendar.Days([(At(1, 10), At(3, 14))], Day, Day.AddDays(4), Day);

        Assert.Equal(CalendarDayState.Free, days[Day]);
        Assert.Equal(CalendarDayState.PartlyBusy, days[Day.AddDays(1)]);
        Assert.Equal(CalendarDayState.Unavailable, days[Day.AddDays(2)]);
        Assert.Equal(CalendarDayState.PartlyBusy, days[Day.AddDays(3)]);
        Assert.Equal(CalendarDayState.Free, days[Day.AddDays(4)]);
        Assert.Equal(5, days.Count);
    }

    [Fact]
    public void Days_before_the_first_selectable_day_are_disabled_whatever_holds_them()
    {
        var days = CarCalendar.Days([(At(0, 0), At(2, 0))], Day, Day.AddDays(2), Day.AddDays(1));

        Assert.Equal(CalendarDayState.Disabled, days[Day]);
        Assert.Equal(CalendarDayState.Unavailable, days[Day.AddDays(1)]);
        Assert.Equal(CalendarDayState.Free, days[Day.AddDays(2)]); // ends at midnight: the next day is untouched
    }

    [Fact]
    public void Back_to_back_periods_that_cover_a_whole_day_make_it_unavailable()
    {
        var days = CarCalendar.Days([(At(1, 12), At(2, 0)), (At(1, 0), At(1, 12)), (At(1, 0), At(1, 0))], Day.AddDays(1), Day.AddDays(1), Day);

        Assert.Equal(CalendarDayState.Unavailable, days[Day.AddDays(1)]);
    }

    [Fact]
    public async Task Staff_see_a_cars_bookings_with_the_turnaround_and_can_leave_out_the_booking_they_extend()
    {
        var turnaround = await TurnaroundAsync();
        var car = await _data.CarAsync();
        var booking = await _data.RawBookingAsync(car, await _data.CustomerAsync(),
            _data.Utc(_data.LocalAt(10, 10)), _data.Utc(_data.LocalAt(12, 23, 30)), BookingStatus.Confirmed);
        var today = _data.Clock.Today;

        var days = (await _data.Bookings().CarCalendarAsync(car, today.AddDays(-1), today.AddDays(14))).Value;

        Assert.Equal(CalendarDayState.Disabled, days[today.AddDays(-1)]); // staff: only past days are greyed out
        Assert.Equal(CalendarDayState.Free, days[today]);
        Assert.Equal(CalendarDayState.PartlyBusy, days[today.AddDays(10)]);
        Assert.Equal(CalendarDayState.Unavailable, days[today.AddDays(11)]);
        // 23:30 plus the turnaround runs into day 13 when the turnaround is longer than 30 minutes (D41).
        Assert.Equal(turnaround > 30 ? CalendarDayState.Unavailable : CalendarDayState.PartlyBusy, days[today.AddDays(12)]);
        Assert.Equal(turnaround > 30 ? CalendarDayState.PartlyBusy : CalendarDayState.Free, days[today.AddDays(13)]);
        Assert.Equal(16, days.Count);

        var extending = (await _data.Bookings().CarCalendarAsync(car, today, today.AddDays(14), excludeBookingId: booking)).Value;
        Assert.All(extending.Values, state => Assert.Equal(CalendarDayState.Free, state));
    }

    [Fact]
    public async Task Open_maintenance_blocks_every_day_after_its_start()
    {
        var car = await _data.CarAsync();
        await using (var db = await _data.DbAsync())
        {
            db.MaintenanceRecords.Add(new CarRental.Core.Maintenance.MaintenanceRecord
            {
                CarId = car,
                Type = CarRental.Core.Maintenance.MaintenanceType.Repair,
                StartDate = _data.Utc(_data.LocalAt(5, 9)),
                Notes = "Engine",
            });
            await db.SaveChangesAsync();
        }

        var today = _data.Clock.Today;
        var days = (await _data.Bookings().CarCalendarAsync(car, today.AddDays(4), today.AddDays(40))).Value;

        Assert.Equal(CalendarDayState.Free, days[today.AddDays(4)]);
        Assert.Equal(CalendarDayState.PartlyBusy, days[today.AddDays(5)]); // from 09:00 less the turnaround
        Assert.All(Enumerable.Range(6, 35), d => Assert.Equal(CalendarDayState.Unavailable, days[today.AddDays(d)]));
    }

    [Fact]
    public async Task Renters_see_visible_cars_only_with_days_before_the_lead_time_disabled()
    {
        var (_, userId) = await _data.RenterAsync();
        var visible = await _data.CarAsync();
        var hidden = await _data.CarAsync(status: CarStatus.OutOfService);
        var lead = await LeadTimeMinutesAsync();
        var firstSelectable = DateOnly.FromDateTime(_data.Clock.ToLocal(_core.Time.GetUtcNow().AddMinutes(lead)).DateTime);
        var today = _data.Clock.Today;

        _data.ActAsRenter(userId);
        var days = (await _data.Bookings().CarCalendarAsync(visible, today, today.AddDays(5))).Value;

        Assert.All(days.Where(d => d.Key < firstSelectable), d => Assert.Equal(CalendarDayState.Disabled, d.Value));
        Assert.All(days.Where(d => d.Key >= firstSelectable), d => Assert.Equal(CalendarDayState.Free, d.Value));
        Assert.Equal(BookingErrors.CarNotBookable, (await _data.Bookings().CarCalendarAsync(hidden, today, today.AddDays(5))).Errors.Single().Code);

        _core.CurrentUser.UserId = null;
        _core.CurrentUser.SetRoles(); // a visitor on /book (D1): the same days as a renter
        Assert.Equal(days, (await _data.Bookings().CarCalendarAsync(visible, today, today.AddDays(5))).Value);
        Assert.Equal(BookingErrors.CarNotBookable, (await _data.Bookings().CarCalendarAsync(hidden, today, today.AddDays(5))).Errors.Single().Code);
        _data.ActAsStaff();
        Assert.True((await _data.Bookings().CarCalendarAsync(hidden, today, today.AddDays(5))).IsSuccess); // staff see every car
    }

    [Fact]
    public async Task Picker_time_limits_give_visitors_and_renters_the_lead_time_and_staff_none()
    {
        var lead = await LeadTimeMinutesAsync();
        await using (var db = await _data.DbAsync())
        {
            var minHours = await db.RentalSettings.Select(s => s.MinRentalHours).SingleAsync();
            Assert.Equal(new BookingTimeLimitsDto(0, minHours), await _data.Bookings().TimeLimitsAsync()); // staff (D42)

            _core.CurrentUser.UserId = null;
            _core.CurrentUser.SetRoles(); // the home page search and /book: visitors too
            try
            {
                Assert.Equal(new BookingTimeLimitsDto(lead, minHours), await _data.Bookings().TimeLimitsAsync());
            }
            finally
            {
                _data.ActAsStaff();
            }
        }
    }

    [Fact]
    public async Task A_long_range_is_cut_to_the_maximum()
    {
        var car = await _data.CarAsync();
        var today = _data.Clock.Today;

        var days = (await _data.Bookings().CarCalendarAsync(car, today, today.AddDays(400))).Value;

        Assert.Equal(CarCalendar.MaxDays, days.Count);
    }

    private async Task<int> TurnaroundAsync()
    {
        await using var db = await _data.DbAsync();
        return await db.RentalSettings.Select(s => s.TurnaroundMinutes).SingleAsync();
    }

    private async Task<int> LeadTimeMinutesAsync()
    {
        await using var db = await _data.DbAsync();
        return await db.RentalSettings.Select(s => s.MinLeadTimeMinutes).SingleAsync();
    }
}
