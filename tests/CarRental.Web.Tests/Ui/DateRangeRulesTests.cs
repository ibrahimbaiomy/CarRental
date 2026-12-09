using BlazorKit.Dates;

namespace CarRental.Web.Tests.Ui;

/// <summary>BlazorKit's range picker rules (D65): what a click does, which days can end the range, the month grid, the time steps.</summary>
public class DateRangeRulesTests
{
    private static readonly DateOnly D = new(2027, 3, 10);
    private static readonly TimeOnly Ten = new(10, 0);
    private static readonly Dictionary<DateOnly, DayState> None = [];

    [Fact]
    public void The_first_click_starts_the_range_and_a_later_day_ends_it()
    {
        Assert.Equal((D, (DateOnly?)null), DateRangeRules.Click(null, null, Ten, D, false, None, null, 30));
        Assert.Equal((D, D.AddDays(3)), DateRangeRules.Click(D, null, Ten, D.AddDays(3), false, None, null, 30));
    }

    [Fact]
    public void A_day_before_the_start_or_a_click_after_a_full_range_starts_again()
    {
        Assert.Equal((D.AddDays(-2), (DateOnly?)null), DateRangeRules.Click(D, null, Ten, D.AddDays(-2), false, None, null, 30));
        Assert.Equal((D.AddDays(5), (DateOnly?)null), DateRangeRules.Click(D, D.AddDays(2), Ten, D.AddDays(5), false, None, null, 30));
    }

    [Fact]
    public void The_end_cannot_cross_an_unavailable_day_but_may_cross_a_disabled_or_partly_busy_one()
    {
        var days = new Dictionary<DateOnly, DayState>
        {
            [D.AddDays(1)] = DayState.PartlyBusy,
            [D.AddDays(2)] = DayState.Disabled,
            [D.AddDays(4)] = DayState.Unavailable,
            [D.AddDays(9)] = DayState.Unavailable,
        };

        Assert.Equal(D.AddDays(3), DateRangeRules.LastEnd(D, days));
        Assert.True(DateRangeRules.CanEnd(D, Ten, D.AddDays(1), days, null, 30));
        Assert.False(DateRangeRules.CanEnd(D, Ten, D.AddDays(2), days, null, 30)); // disabled itself
        Assert.True(DateRangeRules.CanEnd(D, Ten, D.AddDays(3), days, null, 30));
        Assert.False(DateRangeRules.CanEnd(D, Ten, D.AddDays(4), days, null, 30));
        Assert.False(DateRangeRules.CanEnd(D, Ten, D.AddDays(6), days, null, 30));
        Assert.Equal((D.AddDays(6), (DateOnly?)null), DateRangeRules.Click(D, null, Ten, D.AddDays(6), false, days, null, 30));
    }

    [Fact]
    public void The_end_can_be_on_the_start_day_only_when_a_later_time_exists()
    {
        Assert.True(DateRangeRules.CanEnd(D, Ten, D, None, null, 30));
        Assert.False(DateRangeRules.CanEnd(D, new TimeOnly(23, 30), D, None, null, 30));
        Assert.False(DateRangeRules.CanEnd(D, Ten, D.AddDays(-1), None, null, 30)); // never before the start
    }

    [Fact]
    public void With_a_fixed_start_a_click_only_moves_the_end_and_days_before_the_minimum_are_disabled()
    {
        var min = D.AddDays(3);
        Assert.Equal(DayState.Disabled, DateRangeRules.StateOf(D.AddDays(2), None, min));
        Assert.Equal((D, D.AddDays(5)), DateRangeRules.Click(D, D.AddDays(3), Ten, D.AddDays(5), true, None, min, 30));
        Assert.Equal((D, D.AddDays(3)), DateRangeRules.Click(D, D.AddDays(3), Ten, D.AddDays(2), true, None, min, 30)); // unchanged
    }

    [Fact]
    public void The_end_time_moves_after_the_start_time_on_the_same_day()
    {
        var earliest = DateRangeRules.EarliestEnd(D.ToDateTime(new TimeOnly(12, 0)), 30, TimeSpan.Zero, null);
        Assert.Equal(new TimeOnly(12, 30), DateRangeRules.TimeFor(D, Ten, earliest, 30));
        Assert.Equal(Ten, DateRangeRules.TimeFor(D.AddDays(1), Ten, earliest, 30));
        Assert.Equal(new TimeOnly(14, 0), DateRangeRules.TimeFor(D, new TimeOnly(14, 0), earliest, 30));
    }

    [Fact]
    public void Past_times_and_times_inside_the_lead_time_cannot_start_and_a_day_with_none_left_cannot_be_the_start()
    {
        var now = D.ToDateTime(new TimeOnly(9, 10));
        var earliestStart = now.AddMinutes(120); // lead time (renters); staff pass none, so only "now"

        Assert.False(DateRangeRules.IsTimeAllowed(D, new TimeOnly(9, 0), now)); // passed
        Assert.True(DateRangeRules.IsTimeAllowed(D, new TimeOnly(9, 30), now));
        Assert.False(DateRangeRules.IsTimeAllowed(D, new TimeOnly(11, 0), earliestStart)); // inside the lead time
        Assert.Equal(new TimeOnly(11, 30), DateRangeRules.FirstTimeFrom(D, earliestStart, 30));
        Assert.Equal(new TimeOnly(11, 30), DateRangeRules.TimeFor(D, Ten, earliestStart, 30)); // a default 10:00 moves on
        Assert.Equal(Ten, DateRangeRules.TimeFor(D.AddDays(1), Ten, earliestStart, 30)); // later days keep it
        Assert.False(DateRangeRules.HasTimeFrom(D.AddDays(-1), now, 30)); // a past day
        Assert.False(DateRangeRules.HasTimeFrom(D, D.ToDateTime(new TimeOnly(23, 40)), 30)); // nothing left today
        Assert.True(DateRangeRules.HasTimeFrom(D, null, 30)); // no "now": no limit
    }

    [Fact]
    public void Returns_shorter_than_the_minimum_or_in_the_past_cannot_be_chosen()
    {
        var start = D.ToDateTime(Ten);
        var earliest = DateRangeRules.EarliestEnd(start, 30, TimeSpan.FromHours(24), null);
        Assert.Equal(start.AddHours(24), earliest);
        Assert.False(DateRangeRules.CanEnd(D, Ten, D, None, null, 30, earliest)); // same day: shorter than 24 h
        Assert.True(DateRangeRules.CanEnd(D, Ten, D.AddDays(1), None, null, 30, earliest));
        Assert.False(DateRangeRules.IsTimeAllowed(D.AddDays(1), new TimeOnly(9, 30), earliest));
        Assert.True(DateRangeRules.IsTimeAllowed(D.AddDays(1), Ten, earliest));
        Assert.Equal((D, D.AddDays(1)), DateRangeRules.Click(D, null, Ten, D.AddDays(1), false, None, null, 30, earliest));

        // A fixed start in the past (Extend): never an end before now; at least one step after the start in any case.
        var now = D.AddDays(3).ToDateTime(new TimeOnly(15, 5));
        Assert.Equal(now, DateRangeRules.EarliestEnd(start, 30, TimeSpan.Zero, now));
        Assert.False(DateRangeRules.CanEnd(D, Ten, D.AddDays(2), None, null, 30, now));
        Assert.Equal(new TimeOnly(15, 30), DateRangeRules.FirstTimeFrom(D.AddDays(3), now, 30));
        Assert.Equal(start.AddMinutes(30), DateRangeRules.EarliestEnd(start, 30, TimeSpan.FromMinutes(10), null));
    }

    [Fact]
    public void Months_start_on_the_cultures_first_day_and_fill_whole_weeks()
    {
        var march = DateRangeRules.MonthCells(new DateOnly(2027, 3, 1), DayOfWeek.Saturday); // 1 March 2027 is a Monday
        Assert.Equal(2, march.TakeWhile(c => c is null).Count());
        Assert.Equal(new DateOnly(2027, 3, 1), march[2]);
        Assert.Equal(0, march.Count % 7);
        Assert.Equal(31, march.Count(c => c is not null));

        var sunday = DateRangeRules.MonthCells(new DateOnly(2027, 3, 1), DayOfWeek.Sunday);
        Assert.Equal(new DateOnly(2027, 3, 1), sunday[1]);
    }

    [Fact]
    public void Times_follow_the_step_through_the_day()
    {
        var times = DateRangeRules.Times(30);
        Assert.Equal(48, times.Count);
        Assert.Equal(TimeOnly.MinValue, times[0]);
        Assert.Equal(new TimeOnly(23, 30), times[^1]);
    }
}
