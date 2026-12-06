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
        Assert.Equal(new TimeOnly(12, 30), DateRangeRules.EndTimeAfter(D, new TimeOnly(12, 0), D, Ten, 30));
        Assert.Equal(Ten, DateRangeRules.EndTimeAfter(D, new TimeOnly(12, 0), D.AddDays(1), Ten, 30));
        Assert.Equal(new TimeOnly(14, 0), DateRangeRules.EndTimeAfter(D, new TimeOnly(12, 0), D, new TimeOnly(14, 0), 30));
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
