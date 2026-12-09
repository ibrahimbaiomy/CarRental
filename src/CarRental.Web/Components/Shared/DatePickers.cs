using BlazorKit.Dates;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using Microsoft.Extensions.Localization;

namespace CarRental.Web.Components.Shared;

/// <summary>The app's side of BlazorKit's <see cref="DateRangePicker"/> (D65): localized texts and Core day states.</summary>
public static class DatePickers
{
    /// <summary>The picker's "now": company-local time from the IClock (D52), never the browser's clock.</summary>
    public static Func<DateTime> Now(IClock clock) => () => clock.ToLocal(clock.UtcNow).DateTime;

    /// <summary>The lead time a picker gives the start (D42: 0 for staff).</summary>
    public static TimeSpan LeadTime(BookingTimeLimitsDto? limits) => TimeSpan.FromMinutes(limits?.LeadTimeMinutes ?? 0);

    /// <summary>The shortest rental a picker allows (MinRentalHours, D42).</summary>
    public static TimeSpan MinDuration(BookingTimeLimitsDto? limits) => TimeSpan.FromHours(limits?.MinRentalHours ?? 0);

    public static DateRangePickerTexts Texts(IStringLocalizer L) => new()
    {
        Placeholder = L["DatePicker_Placeholder"],
        StartLabel = L["Bookings_Pickup"],
        EndLabel = L["Bookings_Return"],
        StartTime = L["DatePicker_PickupTime"],
        EndTime = L["DatePicker_ReturnTime"],
        PreviousMonth = L["DatePicker_PreviousMonth"],
        NextMonth = L["DatePicker_NextMonth"],
        Unavailable = L["DatePicker_Unavailable"],
        PartlyBusy = L["DatePicker_PartlyBusy"],
        NotSelectable = L["DatePicker_NotSelectable"],
        PartlyBusyHint = L["DatePicker_PartlyBusyHint"],
        ChooseStart = L["DatePicker_ChooseStart"],
        ChooseEnd = L["DatePicker_ChooseEnd"],
        Done = L["DatePicker_Done"],
        Loading = L["Common_Loading"],
    };

    /// <summary>A car's calendar from <see cref="BookingService.CarCalendarAsync"/> as picker states; a failed call shows no states (the send still decides).</summary>
    public static async Task<IReadOnlyDictionary<DateOnly, DayState>> DayStatesAsync(Task<Result<IReadOnlyDictionary<DateOnly, CalendarDayState>>> calendar)
    {
        var result = await calendar;
        return result.IsSuccess
            ? result.Value.ToDictionary(day => day.Key, day => ToDayState(day.Value))
            : new Dictionary<DateOnly, DayState>();
    }

    public static DayState ToDayState(CalendarDayState state) => state switch
    {
        CalendarDayState.PartlyBusy => DayState.PartlyBusy,
        CalendarDayState.Unavailable => DayState.Unavailable,
        CalendarDayState.Disabled => DayState.Disabled,
        _ => DayState.Available,
    };
}
