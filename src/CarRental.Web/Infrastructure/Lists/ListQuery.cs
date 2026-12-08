using CarRental.Core.Common;

namespace CarRental.Web.Infrastructure.Lists;

/// <summary>
/// Page, page size and sort of a list in the address (D69): <c>?page=&amp;size=&amp;sort=&amp;dir=</c>, no ids. Values the
/// list does not know fall back (page 1, the DefaultPageSize setting, the list's default order); defaults are left out.
/// </summary>
public static class ListQuery
{
    public const string PageName = "page";
    public const string SizeName = "size";
    public const string SortName = "sort";
    public const string DirectionName = "dir";

    private const int MaxSortLength = 30;

    public static PageRequest Read(int? page, int? size, string? sort, string? direction, int defaultSize)
    {
        var fallback = PageRequest.PageSizes.Contains(defaultSize) ? defaultSize : PageRequest.DefaultPageSize;
        var pageSize = size is { } s && PageRequest.PageSizes.Contains(s) ? s : fallback;
        var key = string.IsNullOrWhiteSpace(sort) || sort.Length > MaxSortLength ? null : sort.Trim().ToLowerInvariant();
        return new PageRequest(Math.Max(1, page ?? 1), pageSize, key, key is not null && string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The query parameters of a request; null removes one from the address.</summary>
    public static IReadOnlyDictionary<string, object?> Parameters(PageRequest request, int defaultSize) => new Dictionary<string, object?>
    {
        [PageName] = request.SafePage == 1 ? null : request.SafePage,
        [SizeName] = request.SafePageSize == defaultSize ? null : request.SafePageSize,
        [SortName] = request.Sort,
        [DirectionName] = request.Sort is null ? null : request.Descending ? "desc" : "asc",
    };
}
