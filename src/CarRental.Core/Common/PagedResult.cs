namespace CarRental.Core.Common;

/// <summary>
/// Paging and sorting input for list queries. Page is 1-based; PageSize is clamped to [1, MaxPageSize]. Sort is a
/// column key the list's <see cref="SortMap{T}"/> knows (unknown or null: the list's default order), Descending its
/// direction (D69).
/// </summary>
public sealed record PageRequest(int Page = 1, int PageSize = PageRequest.DefaultPageSize, string? Sort = null, bool Descending = false)
{
    /// <summary>Used when nothing else is set; the screens use the DefaultPageSize setting (D69).</summary>
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 100;

    /// <summary>The sizes the page-size selector offers and the setting accepts (D69).</summary>
    public static IReadOnlyList<int> PageSizes { get; } = [10, 25, 50, 100];

    public int SafePage => Math.Max(1, Page);

    public int SafePageSize => Math.Clamp(PageSize, 1, MaxPageSize);

    public int Skip => (SafePage - 1) * SafePageSize;
}

/// <summary>One page of a list query (Instructions §9), with the sort that was applied (null: the list's default order).</summary>
public sealed class PagedResult<T>
{
    public PagedResult(IReadOnlyList<T> items, int totalCount, int page, int pageSize, string? sort = null, bool descending = false)
    {
        Items = items;
        TotalCount = totalCount;
        Page = page;
        PageSize = pageSize;
        Sort = sort;
        Descending = descending;
    }

    public string? Sort { get; }

    public bool Descending { get; }

    public IReadOnlyList<T> Items { get; }

    public int TotalCount { get; }

    public int Page { get; }

    public int PageSize { get; }

    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    public bool HasPrevious => Page > 1;

    public bool HasNext => Page < TotalPages;
}
