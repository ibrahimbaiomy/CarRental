namespace BlazorKit.Dates;

/// <summary>
/// The choosing rules of <see cref="DateRangePicker"/>, apart from the markup so they can be tested: which days
/// can be clicked, what a click does, the month grid and the time steps.
/// </summary>
public static class DateRangeRules
{
    /// <summary>A day's state: before <paramref name="minDate"/> it is disabled, otherwise what the loader said (default available).</summary>
    public static DayState StateOf(DateOnly day, IReadOnlyDictionary<DateOnly, DayState> days, DateOnly? minDate) =>
        minDate is DateOnly min && day < min ? DayState.Disabled : days.GetValueOrDefault(day, DayState.Available);

    public static bool IsSelectable(DayState state) => state is DayState.Available or DayState.PartlyBusy;

    /// <summary>The last day an end can fall on after <paramref name="start"/>: the day before the first unavailable day; null when none is known.</summary>
    public static DateOnly? LastEnd(DateOnly start, IReadOnlyDictionary<DateOnly, DayState> days)
    {
        DateOnly? first = null;
        foreach (var (day, state) in days)
        {
            if (state == DayState.Unavailable && day > start && (first is null || day < first))
            {
                first = day;
            }
        }

        return first?.AddDays(-1);
    }

    /// <summary>
    /// Whether <paramref name="day"/> can be the end for <paramref name="start"/> at <paramref name="startTime"/>: selectable,
    /// not before the start, not across an unavailable day, and holding a time at or after <paramref name="earliestEnd"/>
    /// (default: one step after the start, so on the start day only when a later time exists; see <see cref="EarliestEnd"/>).
    /// </summary>
    public static bool CanEnd(DateOnly start, TimeOnly startTime, DateOnly day, IReadOnlyDictionary<DateOnly, DayState> days,
        DateOnly? minDate, int stepMinutes, DateTime? earliestEnd = null)
    {
        if (day < start || !IsSelectable(StateOf(day, days, minDate)))
        {
            return false;
        }

        if (LastEnd(start, days) is DateOnly last && day > last)
        {
            return false;
        }

        return HasTimeFrom(day, earliestEnd ?? EarliestEnd(start.ToDateTime(startTime), stepMinutes, TimeSpan.Zero, null), stepMinutes);
    }

    /// <summary>
    /// The earliest end for a start: one step after it, or <paramref name="minDuration"/> after it when longer (a minimum
    /// rental), and never before <paramref name="now"/> (an end in the past).
    /// </summary>
    public static DateTime EarliestEnd(DateTime start, int stepMinutes, TimeSpan minDuration, DateTime? now)
    {
        var step = TimeSpan.FromMinutes(Math.Clamp(stepMinutes, 1, 24 * 60));
        var earliest = start + (minDuration > step ? minDuration : step);
        return now is DateTime n && n > earliest ? n : earliest;
    }

    /// <summary>Whether <paramref name="time"/> on <paramref name="day"/> is at or after <paramref name="earliest"/> (always, when there is none).</summary>
    public static bool IsTimeAllowed(DateOnly day, TimeOnly time, DateTime? earliest) => earliest is not DateTime e || day.ToDateTime(time) >= e;

    /// <summary>The first step time of <paramref name="day"/> at or after <paramref name="earliest"/>; null when the day has none left.</summary>
    public static TimeOnly? FirstTimeFrom(DateOnly day, DateTime? earliest, int stepMinutes)
    {
        foreach (var time in Times(stepMinutes))
        {
            if (IsTimeAllowed(day, time, earliest))
            {
                return time;
            }
        }

        return null;
    }

    public static bool HasTimeFrom(DateOnly day, DateTime? earliest, int stepMinutes) => FirstTimeFrom(day, earliest, stepMinutes) is not null;

    /// <summary>A time for <paramref name="day"/>: <paramref name="wanted"/> when allowed, else the first allowed one (null: none left that day).</summary>
    public static TimeOnly? TimeFor(DateOnly day, TimeOnly wanted, DateTime? earliest, int stepMinutes) =>
        IsTimeAllowed(day, wanted, earliest) ? wanted : FirstTimeFrom(day, earliest, stepMinutes);

    /// <summary>
    /// A click on <paramref name="day"/> (already known to be selectable). With a fixed start the day becomes the end.
    /// Otherwise: no start yet, a full range already chosen, or a day before the start starts again; a valid day after
    /// the start becomes the end; a day the end cannot reach (across an unavailable day) starts again.
    /// </summary>
    public static (DateOnly? Start, DateOnly? End) Click(DateOnly? start, DateOnly? end, TimeOnly startTime, DateOnly day,
        bool fixedStart, IReadOnlyDictionary<DateOnly, DayState> days, DateOnly? minDate, int stepMinutes, DateTime? earliestEnd = null)
    {
        if (fixedStart)
        {
            return start is DateOnly s && CanEnd(s, startTime, day, days, minDate, stepMinutes, earliestEnd) ? (start, day) : (start, end);
        }

        if (start is not DateOnly current || end is not null || day < current)
        {
            return (day, null);
        }

        return CanEnd(current, startTime, day, days, minDate, stepMinutes, earliestEnd) ? (start, day) : (day, null);
    }

    /// <summary>The month as weeks of 7 cells starting on <paramref name="firstDay"/>; empty cells are null.</summary>
    public static IReadOnlyList<DateOnly?> MonthCells(DateOnly month, DayOfWeek firstDay)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        var lead = ((int)first.DayOfWeek - (int)firstDay + 7) % 7;
        var count = DateTime.DaysInMonth(month.Year, month.Month);
        var cells = new List<DateOnly?>(42);
        cells.AddRange(Enumerable.Repeat<DateOnly?>(null, lead));
        for (var i = 0; i < count; i++)
        {
            cells.Add(first.AddDays(i));
        }

        while (cells.Count % 7 != 0)
        {
            cells.Add(null);
        }

        return cells;
    }

    /// <summary>The times of one day on <paramref name="stepMinutes"/> steps, from 00:00.</summary>
    public static IReadOnlyList<TimeOnly> Times(int stepMinutes)
    {
        var step = Math.Clamp(stepMinutes, 1, 24 * 60);
        var times = new List<TimeOnly>();
        for (var minutes = 0; minutes < 24 * 60; minutes += step)
        {
            times.Add(new TimeOnly(minutes / 60, minutes % 60));
        }

        return times;
    }

    public static TimeOnly LastTime(int stepMinutes) => Times(stepMinutes)[^1];
}
