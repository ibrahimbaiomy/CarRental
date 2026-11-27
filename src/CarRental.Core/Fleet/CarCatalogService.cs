using CarRental.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Fleet;

public sealed record PublicCategoryDto(string Slug, string NameAr, string NameEn, int CarCount);

/// <summary>Values for the public filter dropdowns, built from the visible cars (D1).</summary>
public sealed record PublicCarFilterOptionsDto(
    IReadOnlyList<PublicCategoryDto> Categories,
    IReadOnlyList<string> Makes,
    IReadOnlyList<string> Models,
    IReadOnlyList<string> Colors);

/// <summary>
/// Public catalog helpers (anonymous). Visible cars are active and not <see cref="CarStatus.OutOfService"/>
/// (D32). The car search itself (filters, dates, totals) is <c>BookingService.SearchAsync</c>, because it
/// needs availability and pricing. Filters use slugs and names, never ids (D48).
/// </summary>
public class CarCatalogService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;

    public CarCatalogService(IDbContextFactory<AppDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    /// <summary>Categories that have at least one visible car.</summary>
    public async Task<IReadOnlyList<PublicCategoryDto>> CategoriesAsync()
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        return await CategoriesAsync(db);
    }

    /// <summary>
    /// Dropdown values from the visible cars: categories, makes, models (only the chosen make's models
    /// when <paramref name="make"/> is set) and colors.
    /// </summary>
    public async Task<PublicCarFilterOptionsDto> FilterOptionsAsync(string? make)
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var cars = Visible(db);

        var makes = await cars.Select(c => c.Make).Distinct().OrderBy(m => m).ToListAsync();

        var modelQuery = cars;
        if (!string.IsNullOrWhiteSpace(make))
        {
            var chosen = make.Trim();
            modelQuery = modelQuery.Where(c => c.Make == chosen);
        }

        var models = await modelQuery.Select(c => c.Model).Distinct().OrderBy(m => m).ToListAsync();
        var colors = await cars.Where(c => c.Color != null && c.Color != "")
            .Select(c => c.Color!).Distinct().OrderBy(c => c).ToListAsync();

        return new PublicCarFilterOptionsDto(await CategoriesAsync(db), makes, models, colors);
    }

    private static async Task<IReadOnlyList<PublicCategoryDto>> CategoriesAsync(AppDbContext db) =>
        await db.CarCategories.AsNoTracking()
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

    private static IQueryable<Car> Visible(AppDbContext db) =>
        db.Cars.AsNoTracking().Where(c => c.IsActive && c.Status != CarStatus.OutOfService);
}
