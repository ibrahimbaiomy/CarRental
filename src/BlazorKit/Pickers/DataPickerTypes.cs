using Microsoft.AspNetCore.Components;

namespace BlazorKit.Pickers;

/// <summary>One column of the <see cref="DataPicker{TItem}"/> result table.</summary>
/// <param name="Header">Column title.</param>
/// <param name="Value">The cell text of an item.</param>
/// <param name="Ltr">Numbers, phones, codes: shown left to right on RTL pages too.</param>
public sealed record DataPickerColumn<TItem>(string Header, Func<TItem, string?> Value, bool Ltr = false)
{
    /// <summary>Cell markup instead of the text (badges); <see cref="Value"/> stays the plain text.</summary>
    public RenderFragment<TItem>? Template { get; init; }
}

/// <summary>The picker's texts, given by the host in its language.</summary>
public sealed class DataPickerTexts
{
    public required string Placeholder { get; init; }

    public required string NoResults { get; init; }

    public required string Loading { get; init; }

    public required string Clear { get; init; }

    /// <summary>Name of the result list for screen readers.</summary>
    public required string Results { get; init; }
}

/// <summary>Pure keyboard rules of the result list.</summary>
public static class DataPickerRules
{
    /// <summary>The active row after ArrowDown (+1) or ArrowUp (−1), wrapping; −1 when the list is empty.</summary>
    public static int Move(int active, int count, int delta) =>
        count <= 0 ? -1 : active < 0 ? (delta > 0 ? 0 : count - 1) : (((active + delta) % count) + count) % count;
}
