namespace BlazorKit.Dates;

/// <summary>How a day looks and behaves in <see cref="DateRangePicker"/>.</summary>
public enum DayState
{
    /// <summary>Selectable, nothing special.</summary>
    Available,

    /// <summary>Selectable, shown amber: part of the day is taken, the host checks the time later.</summary>
    PartlyBusy,

    /// <summary>Not selectable, shown red; a range cannot cross it.</summary>
    Unavailable,

    /// <summary>Not selectable, greyed out (past, too early); a range may cross it.</summary>
    Disabled,
}

/// <summary>A start and an end, each a date with a time; either may be missing while the user is choosing.</summary>
public readonly record struct DateRange(DateTime? Start, DateTime? End)
{
    public bool IsComplete => Start is not null && End is not null;
}

/// <summary>Loads the states of the days from <c>from</c> to <c>to</c> (inclusive); days left out are <see cref="DayState.Available"/>.</summary>
public delegate Task<IReadOnlyDictionary<DateOnly, DayState>> DayStatesLoader(DateOnly from, DateOnly to, CancellationToken cancellationToken);

/// <summary>Every text <see cref="DateRangePicker"/> shows or reads out; the host supplies them in its language.</summary>
public sealed class DateRangePickerTexts
{
    /// <summary>Shown in the closed field when nothing is chosen.</summary>
    public required string Placeholder { get; init; }

    public required string StartLabel { get; init; }

    public required string EndLabel { get; init; }

    public required string StartTime { get; init; }

    public required string EndTime { get; init; }

    public required string PreviousMonth { get; init; }

    public required string NextMonth { get; init; }

    /// <summary>Legend and screen-reader text for <see cref="DayState.Unavailable"/>.</summary>
    public required string Unavailable { get; init; }

    /// <summary>Legend and screen-reader text for <see cref="DayState.PartlyBusy"/>.</summary>
    public required string PartlyBusy { get; init; }

    /// <summary>Screen-reader text for a day that cannot be chosen for another reason.</summary>
    public required string NotSelectable { get; init; }

    /// <summary>Shown under the legend when partly busy days exist, e.g. "the time is checked when you send".</summary>
    public required string PartlyBusyHint { get; init; }

    /// <summary>Prompt while the start is being chosen.</summary>
    public required string ChooseStart { get; init; }

    /// <summary>Prompt while the end is being chosen.</summary>
    public required string ChooseEnd { get; init; }

    public required string Done { get; init; }

    /// <summary>The "Clear" button of a Clearable picker; without it no button shows.</summary>
    public string? Clear { get; init; }

    public required string Loading { get; init; }
}
