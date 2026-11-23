using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Common;

public static class QueryableExtensions
{
    /// <summary>Counts and fetches one page. The query must already be ordered and projected to a Dto.</summary>
    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> query,
        PageRequest request,
        CancellationToken cancellationToken = default)
    {
        var total = await query.CountAsync(cancellationToken);
        var items = await query.Skip(request.Skip).Take(request.SafePageSize).ToListAsync(cancellationToken);
        return new PagedResult<T>(items, total, request.SafePage, request.SafePageSize);
    }
}
