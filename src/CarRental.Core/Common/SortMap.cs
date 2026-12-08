using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Common;

/// <summary>
/// The sortable columns of one list (D69): a key per column (it appears in the address as <c>sort=</c>), the list's
/// default order when no known key is asked for, and a tie-break so paging is stable. Built once per service.
/// </summary>
public sealed class SortMap<T>
{
    private readonly Dictionary<string, Func<IQueryable<T>, bool, IOrderedQueryable<T>>> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<IQueryable<T>, IOrderedQueryable<T>> _default;
    private readonly Func<IOrderedQueryable<T>, IOrderedQueryable<T>> _tieBreak;

    /// <param name="defaultOrder">The order without a sort key (it should end with its own tie-break).</param>
    /// <param name="tieBreak">Added after a chosen column, e.g. <c>q => q.ThenByDescending(x => x.Id)</c>.</param>
    public SortMap(Func<IQueryable<T>, IOrderedQueryable<T>> defaultOrder, Func<IOrderedQueryable<T>, IOrderedQueryable<T>> tieBreak)
    {
        _default = defaultOrder;
        _tieBreak = tieBreak;
    }

    public IReadOnlyCollection<string> Keys => _keys.Keys;

    public SortMap<T> Add<TKey>(string key, Expression<Func<T, TKey>> by)
    {
        _keys[key] = (query, descending) => descending ? query.OrderByDescending(by) : query.OrderBy(by);
        return this;
    }

    /// <summary>The key that will be applied (its canonical spelling), or null for the default order.</summary>
    public string? Resolve(string? key) =>
        key is not null && _keys.ContainsKey(key) ? _keys.Keys.First(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) : null;

    public IOrderedQueryable<T> Apply(IQueryable<T> query, PageRequest page) =>
        Resolve(page.Sort) is { } key ? _tieBreak(_keys[key](query, page.Descending)) : _default(query);

    /// <summary>Sorts, counts, takes one page and projects it; the result carries the applied sort.</summary>
    public async Task<PagedResult<TDto>> PageAsync<TDto>(
        IQueryable<T> query,
        PageRequest page,
        Expression<Func<T, TDto>> projection,
        CancellationToken cancellationToken = default)
    {
        var total = await query.CountAsync(cancellationToken);
        var items = await Apply(query, page).Skip(page.Skip).Take(page.SafePageSize).Select(projection).ToListAsync(cancellationToken);
        var key = Resolve(page.Sort);
        return new PagedResult<TDto>(items, total, page.SafePage, page.SafePageSize, key, key is not null && page.Descending);
    }
}

/// <summary>Builds a <see cref="SortMap{T}"/> for a query whose row type is anonymous (type inference).</summary>
public static class SortMap
{
    public static SortMap<T> For<T>(
        IQueryable<T> query,
        Func<IQueryable<T>, IOrderedQueryable<T>> defaultOrder,
        Func<IOrderedQueryable<T>, IOrderedQueryable<T>> tieBreak)
    {
        ArgumentNullException.ThrowIfNull(query);
        return new SortMap<T>(defaultOrder, tieBreak);
    }
}
