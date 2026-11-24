using CarRental.Core.Common;
using CarRental.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Fleet;

public sealed record PublicCategoryDto(string Slug, string NameAr, string NameEn, int CarCount);

/// <summary>
/// Public car listing (anonymous). Shows active cars that are not <see cref="CarStatus.OutOfService"/>
/// (D32). Date availability arrives with bookings (Session 4). The category filter uses the category
/// slug, not the id, because ids never appear in URLs (D48).
/// </summary>
public class CarCatalogService
{
    public const int PageSize = 12;

    private readonly IDbContextFactory<AppDbContext> _contextFactory;

    public CarCatalogService(IDbContextFactory<AppDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<PagedResult<PublicCarDto>> ListAsync(string? categorySlug, int page)
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var query = Visible(db);

        if (!string.IsNullOrWhiteSpace(categorySlug))
        {
            var slug = categorySlug.Trim().ToLowerInvariant();
            query = query.Where(c => c.Category!.Slug == slug);
        }

        return await query
            .OrderBy(c => c.DailyPrice).ThenBy(c => c.Make).ThenBy(c => c.Model).ThenBy(c => c.Id)
            .Select(c => new PublicCarDto(
                c.Id,
                c.Make,
                c.Model,
                c.Year,
                c.Category!.NameAr,
                c.Category.NameEn,
                c.DailyPrice,
                c.Category.DepositAmount,
                c.Images.Where(i => i.IsPrimary).Select(i => i.ThumbnailPath).FirstOrDefault()))
            .ToPagedResultAsync(new PageRequest(page, PageSize));
    }

    /// <summary>Categories that have at least one visible car.</summary>
    public async Task<IReadOnlyList<PublicCategoryDto>> CategoriesAsync()
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        return await db.CarCategories.AsNoTracking()
            .Select(c => new
            {
                c.Slug,
                c.NameAr,
                c.NameEn,
                Count = c.Cars.Count(car => car.IsActive && car.Status != CarStatus.OutOfService),
            })
            .Where(c => c.Count > 0)
            .OrderBy(c => c.NameEn)
            .Select(c => new PublicCategoryDto(c.Slug, c.NameAr, c.NameEn, c.Count))
            .ToListAsync();
    }

    private static IQueryable<Car> Visible(AppDbContext db) =>
        db.Cars.AsNoTracking().Where(c => c.IsActive && c.Status != CarStatus.OutOfService);
}
