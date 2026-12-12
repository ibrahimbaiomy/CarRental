using System.Linq.Expressions;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Settings;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Fleet;

/// <summary>The three car sections of the public home page (D64); each may be empty and may share cars.</summary>
public sealed record HomeCarsDto(
    IReadOnlyList<PublicCarDto> Featured,
    IReadOnlyList<PublicCarDto> LowestPrice,
    IReadOnlyList<PublicCarDto> MostRequested);

/// <summary>
/// The home hero (D71): <see cref="ImagePath"/> is the picture to show (null: the hero without a photo);
/// <see cref="Car"/> is set when the picture is that car's photo, so the hero shows its plate tag.
/// </summary>
public sealed record HomeHeroDto(string? ImagePath, PublicCarDto? Car)
{
    public static HomeHeroDto None { get; } = new(null, null);
}

public sealed record PublicCategoryDto(string Slug, string NameAr, string NameEn, int CarCount);

/// <summary>A model name in the public filter and the makes that have it.</summary>
public sealed record PublicModelOptionDto(string Name, IReadOnlyList<string> Makes);

/// <summary>Values for the public filters, built from the visible cars (D1). Colors are the fixed <see cref="CarColor"/> list.</summary>
public sealed record PublicCarFilterOptionsDto(
    IReadOnlyList<PublicCategoryDto> Categories,
    IReadOnlyList<string> Makes,
    IReadOnlyList<PublicModelOptionDto> Models)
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
    /// <summary>Cars per home section (D64).</summary>
    public const int HomeSectionSize = 6;

    /// <summary>"Most requested" counts bookings confirmed in this many days (D64).</summary>
    public const int MostRequestedDays = 90;

    /// <summary>A featured car's photo becomes the home hero only from this width in pixels (D71).</summary>
    public const int HeroPhotoMinWidth = 1200;

    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly IClock _clock;
    private readonly IRuntimeSettings _settings;

    public CarCatalogService(IDbContextFactory<AppDbContext> contextFactory, IClock clock, IRuntimeSettings settings)
    {
        _contextFactory = contextFactory;
        _clock = clock;
        _settings = settings;
    }

    /// <summary>
    /// The home hero picture (D71), in this order: the hero image set in Settings; else the primary photo of the
    /// first featured car (the first card of the Featured section) when its stored width is at least
    /// <see cref="HeroPhotoMinWidth"/>; else none. A narrower photo, or one stored before sizes were recorded,
    /// gives the hero without a photo; later featured cars are not tried.
    /// </summary>
    public async Task<HomeHeroDto> HeroAsync()
    {
        if (!string.IsNullOrEmpty(_settings.HeroImagePath))
        {
            return new HomeHeroDto(_settings.HeroImagePath, null);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var first = await FeaturedOrder(Visible(db).Where(c => c.IsFeatured && c.Images.Any(i => i.IsPrimary)))
            .Select(c => new
            {
                Card = new PublicCarDto(c.Id, c.Make, c.Model, c.Year, c.Category!.NameAr, c.Category.NameEn, c.DailyPrice,
                    c.Category.DepositAmount, c.Images.Where(i => i.IsPrimary).Select(i => i.ThumbnailPath).FirstOrDefault(),
                    c.Color, c.Mileage, c.Slug),
                Photo = c.Images.Where(i => i.IsPrimary).Select(i => new { i.Path, i.Width }).FirstOrDefault(),
            })
            .FirstOrDefaultAsync();

        return first?.Photo is { Width: >= HeroPhotoMinWidth } photo
            ? new HomeHeroDto(photo.Path, first.Card)
            : HomeHeroDto.None;
    }

    /// <summary>Order of the Featured section, shared by the hero (D64, D71).</summary>
    private static IQueryable<Car> FeaturedOrder(IQueryable<Car> cars) => cars.OrderBy(c => c.DailyPrice).ThenBy(c => c.Id);

    /// <summary>
    /// The home page sections (D64), all from visible cars (active, not OutOfService) that have a photo:
    /// Featured (the car's toggle), Lowest price (by daily price) and Most requested (the most bookings that
    /// reached Confirmed, by the time they were confirmed, in the last <see cref="MostRequestedDays"/> days;
    /// a booking cancelled after confirmation still counts). Up to <see cref="HomeSectionSize"/> each.
    /// </summary>
    public async Task<HomeCarsDto> HomeCarsAsync()
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var shown = Visible(db).Where(c => c.Images.Any(i => i.IsPrimary));

        var featured = await FeaturedOrder(shown.Where(c => c.IsFeatured))
            .Take(HomeSectionSize).Select(PublicCar).ToListAsync();

        var lowest = await shown
            .OrderBy(c => c.DailyPrice).ThenBy(c => c.Id)
            .Take(HomeSectionSize).Select(PublicCar).ToListAsync();

        var since = _clock.UtcNow.AddDays(-MostRequestedDays);
        var requests = db.Bookings.AsNoTracking()
            .Where(b => b.ConfirmedAt != null && b.ConfirmedAt >= since)
            .GroupBy(b => b.CarId)
            .Select(g => new { CarId = g.Key, Count = g.Count() });
        var mostIds = await shown
            .Join(requests, c => c.Id, r => r.CarId, (c, r) => new { c.Id, c.DailyPrice, r.Count })
            .OrderByDescending(x => x.Count).ThenBy(x => x.DailyPrice).ThenBy(x => x.Id)
            .Take(HomeSectionSize).Select(x => x.Id).ToListAsync();
        var mostCars = await shown.Where(c => mostIds.Contains(c.Id)).Select(PublicCar).ToListAsync();
        var most = mostIds.Select(id => mostCars.Single(c => c.Id == id)).ToList();

        return new HomeCarsDto(featured, lowest, most);
    }

    /// <summary>The public card of a car (D1); shared with the car search.</summary>
    internal static readonly Expression<Func<Car, PublicCarDto>> PublicCar = c => new PublicCarDto(
        c.Id,
        c.Make,
        c.Model,
        c.Year,
        c.Category!.NameAr,
        c.Category.NameEn,
        c.DailyPrice,
        c.Category.DepositAmount,
        c.Images.Where(i => i.IsPrimary).Select(i => i.ThumbnailPath).FirstOrDefault(),
        c.Color,
        c.Mileage,
        c.Slug);

    /// <summary>
    /// The visible car (D32) with this public slug (D48), any case; null when there is none. The booking page
    /// (<c>/book/{slug}</c>) finds its car with it; anonymous allowed.
    /// </summary>
    public async Task<int?> BookableCarIdAsync(string? slug)
    {
        var clean = slug?.Trim().ToLowerInvariant();
        if (!Slugs.IsValid(clean))
        {
            return null;
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var ids = await Visible(db).Where(c => c.Slug == clean).Select(c => c.Id).Take(1).ToListAsync();
        return ids.Count == 0 ? null : ids[0];
    }

    /// <summary>Categories that have at least one visible car.</summary>
    public async Task<IReadOnlyList<PublicCategoryDto>> CategoriesAsync()
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        return await CategoriesAsync(db);
    }

    /// <summary>
    /// Filter values from the visible cars: categories, makes, every model with its makes (the page narrows
    /// them to the selected makes with <see cref="PublicCarFilterOptionsDto.ModelsOf"/>).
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
        return new PublicCarFilterOptionsDto(await CategoriesAsync(db), makes, models);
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
