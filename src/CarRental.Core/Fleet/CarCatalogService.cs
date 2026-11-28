using CarRental.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Fleet;

public sealed record PublicCategoryDto(string Slug, string NameAr, string NameEn, int CarCount);

/// <summary>A model name in the public filter and the makes that have it.</summary>
public sealed record PublicModelOptionDto(string Name, IReadOnlyList<string> Makes);

/// <summary>Values for the public filters, built from the visible cars (D1).</summary>
public sealed record PublicCarFilterOptionsDto(
    IReadOnlyList<PublicCategoryDto> Categories,
    IReadOnlyList<string> Makes,
    IReadOnlyList<PublicModelOptionDto> Models,
    IReadOnlyList<string> Colors)
{
    /// <summary>The models to offer for the selected makes: all of them when no make is selected (D1).</summary>
    public IReadOnlyList<PublicModelOptionDto> ModelsOf(IEnumerable<string?>? makes)
    {
        var selected = CarCatalogService.Clean(makes);
        return selected.Count == 0
            ? Models
            : Models.Where(m => m.Makes.Any(make => selected.Contains(make, StringComparer.OrdinalIgnoreCase))).ToList();
    }
}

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
    /// Filter values from the visible cars: categories, makes, every model with its makes (the page narrows
    /// them to the selected makes with <see cref="PublicCarFilterOptionsDto.ModelsOf"/>) and colors.
    /// </summary>
    public async Task<PublicCarFilterOptionsDto> FilterOptionsAsync()
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var cars = Visible(db);

        var makes = await cars.Select(c => c.Make).Distinct().OrderBy(m => m).ToListAsync();
        var pairs = await cars.Select(c => new { c.Model, c.Make }).Distinct().ToListAsync();
        var models = pairs
            .GroupBy(p => p.Model, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new PublicModelOptionDto(g.Key,
                g.Select(p => p.Make).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList()))
            .ToList();
        var colors = await cars.Where(c => c.Color != null && c.Color != "")
            .Select(c => c.Color!).Distinct().OrderBy(c => c).ToListAsync();

        return new PublicCarFilterOptionsDto(await CategoriesAsync(db), makes, models, colors);
    }

    /// <summary>
    /// The selected models that belong to the selected makes (D1): with no make selected every model is
    /// kept; otherwise a model left over from a make that is no longer selected is dropped.
    /// </summary>
    internal static async Task<IReadOnlyList<string>> KeepModelsOfMakesAsync(AppDbContext db, IReadOnlyList<string> makes, IReadOnlyList<string> models)
    {
        if (makes.Count == 0 || models.Count == 0)
        {
            return models;
        }

        var matching = await Visible(db).Where(c => makes.Contains(c.Make) && models.Contains(c.Model))
            .Select(c => c.Model).Distinct().ToListAsync();
        return models.Where(m => matching.Contains(m, StringComparer.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>Trimmed, non-empty, distinct (case-insensitive) values of a multi-value filter.</summary>
    internal static IReadOnlyList<string> Clean(IEnumerable<string?>? values) =>
        values?.Select(v => v?.Trim()).Where(v => !string.IsNullOrEmpty(v)).Select(v => v!)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? [];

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

    internal static IQueryable<Car> Visible(AppDbContext db) =>
        db.Cars.AsNoTracking().Where(c => c.IsActive && c.Status != CarStatus.OutOfService);
}
