namespace BlazorKit.Tables;

/// <summary>Pure rules of a sortable column header.</summary>
public static class TableSort
{
    /// <summary>
    /// The sort after a header click: the same column flips its direction; another column starts ascending
    /// (or descending when <paramref name="startDescending"/>, e.g. dates and amounts newest/largest first).
    /// </summary>
    public static (string Key, bool Descending) Next(string? currentKey, bool currentDescending, string clicked, bool startDescending = false) =>
        string.Equals(currentKey, clicked, StringComparison.OrdinalIgnoreCase)
            ? (clicked, !currentDescending)
            : (clicked, startDescending);

    /// <summary>The aria-sort value of a column.</summary>
    public static string AriaSort(string? currentKey, bool currentDescending, string key) =>
        !string.Equals(currentKey, key, StringComparison.OrdinalIgnoreCase) ? "none" : currentDescending ? "descending" : "ascending";
}
