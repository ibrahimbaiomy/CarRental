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
    /// not before the start, not across an unavailable day, and on the start day only when a later time exists.
    /// </summary>
    public static bool CanEnd(DateOnly start, TimeOnly startTime, DateOnly day, IReadOnlyDictionary<DateOnly, DayState> days,
        DateOnly? minDate, int stepMinutes)
    {
        if (day < start || !IsSelectable(StateOf(day, days, minDate)))
        {
            return false;
        }

        if (LastEnd(start, days) is DateOnly last && day > last)
        {
            return false;
        }

        return day > start || startTime < LastTime(stepMinutes);
    }

    /// <summary>
    /// A click on <paramref name="day"/> (already known to be selectable). With a fixed start the day becomes the end.
    /// Otherwise: no start yet, a full range already chosen, or a day before the start starts again; a valid day after
    /// the start becomes the end; a day the end cannot reach (across an unavailable day) starts again.
    /// </summary>
    public static (DateOnly? Start, DateOnly? End) Click(DateOnly? start, DateOnly? end, TimeOnly startTime, DateOnly day,
        bool fixedStart, IReadOnlyDictionary<DateOnly, DayState> days, DateOnly? minDate, int stepMinutes)
    {
        if (fixedStart)
        {
            return start is DateOnly s && CanEnd(s, startTime, day, days, minDate, stepMinutes) ? (start, day) : (start, end);
        }

        if (start is not DateOnly current || end is not null || day < current)
        {
            return (day, null);
        }

        return CanEnd(current, startTime, day, days, minDate, stepMinutes) ? (start, day) : (day, null);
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

    /// <summary>The time put on the end when the start moves: kept if still after the start on the same day, else the next step.</summary>
    public static TimeOnly EndTimeAfter(DateOnly start, TimeOnly startTime, DateOnly end, TimeOnly endTime, int stepMinutes)
    {
        if (end > start || endTime > startTime)
        {
            return endTime;
        }

        return Times(stepMinutes).FirstOrDefault(t => t > startTime, endTime);
    }
}
