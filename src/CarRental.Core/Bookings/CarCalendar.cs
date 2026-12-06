namespace CarRental.Core.Bookings;

/// <summary>How one company-local day looks in the date picker for a car (D65).</summary>
public enum CalendarDayState
{
    /// <summary>Nothing holds the car on that day.</summary>
    Free,

    /// <summary>Part of the day is taken: the day can be chosen, the time is checked when the booking is sent (D31).</summary>
    PartlyBusy,

    /// <summary>The whole day is taken: it cannot be chosen, and a range cannot cross it.</summary>
    Unavailable,

    /// <summary>Past, or before the lead time for an online booking: greyed out.</summary>
    Disabled,
}

/// <summary>
/// Day states from the car's busy periods (D31, D41, turnaround included), in company-local time (D65).
/// A hint for choosing dates; sending the booking decides under the lock.
/// </summary>
public static class CarCalendar
{
    /// <summary>The most days one request may ask for (two months on screen plus a margin).</summary>
    public const int MaxDays = 93;

    /// <summary>
    /// One state per day from <paramref name="from"/> to <paramref name="to"/> (inclusive). Days before
    /// <paramref name="firstSelectable"/> are <see cref="CalendarDayState.Disabled"/>. A day fully inside one
    /// merged busy period is <see cref="CalendarDayState.Unavailable"/>; a day a period touches for some time
    /// is <see cref="CalendarDayState.PartlyBusy"/>. A period that ends exactly at midnight does not touch the
    /// next day (a booking may start at a period's end).
    /// </summary>
    public static IReadOnlyDictionary<DateOnly, CalendarDayState> Days(
        IEnumerable<(DateTime FromLocal, DateTime ToLocal)> busy,
        DateOnly from,
        DateOnly to,
        DateOnly firstSelectable)
    {
        var periods = Merge(busy);
        var days = new Dictionary<DateOnly, CalendarDayState>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (day < firstSelectable)
            {
                days[day] = CalendarDayState.Disabled;
                continue;
            }

            var start = day.ToDateTime(TimeOnly.MinValue);
            var end = start.AddDays(1);
            var state = CalendarDayState.Free;
            foreach (var (pFrom, pTo) in periods)
            {
                if (pFrom <= start && pTo >= end)
                {
                    state = CalendarDayState.Unavailable;
                    break;
                }

                if (pFrom < end && pTo > start)
                {
                    state = CalendarDayState.PartlyBusy;
                }
            }

            days[day] = state;
        }

        return days;
    }

    /// <summary>Sorted, with overlapping or touching periods joined, so a day covered by two back-to-back periods is unavailable.</summary>
    private static List<(DateTime From, DateTime To)> Merge(IEnumerable<(DateTime FromLocal, DateTime ToLocal)> busy)
    {
        var merged = new List<(DateTime From, DateTime To)>();
        foreach (var (from, to) in busy.Where(p => p.ToLocal > p.FromLocal).OrderBy(p => p.FromLocal))
        {
            if (merged.Count > 0 && from <= merged[^1].To)
            {
                if (to > merged[^1].To)
                {
                    merged[^1] = (merged[^1].From, to);
                }

                continue;
            }

            merged.Add((from, to));
        }

        return merged;
    }
}
