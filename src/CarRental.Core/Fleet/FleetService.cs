using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CarRental.Core.Fleet;

public static class FleetErrors
{
    public const string DuplicatePlate = "Fleet.DuplicatePlate";
    public const string CategoryNotFound = "Fleet.CategoryNotFound";
    public const string CategoryInUse = "Fleet.CategoryInUse";
    public const string InvalidSlug = "Fleet.InvalidSlug";
    public const string DuplicateSlug = "Fleet.DuplicateSlug";
    public const string YearOutOfRange = "Fleet.YearOutOfRange";
    public const string StatusNotEditable = "Fleet.StatusNotEditable";
    public const string CarHasBookings = "Fleet.CarHasBookings";
    public const string CarHasMaintenance = "Fleet.CarHasMaintenance";
    public const string CarHasIncidents = "Fleet.CarHasIncidents";
}

/// <summary>
/// Categories, cars and car images for staff (Instructions §5: Admin and Operations manage,
/// Reception views). Permissions are checked here as well as in the UI (D14).
/// </summary>
public class FleetService
{
    private static readonly string[] ViewRoles = [AppRoles.Admin, AppRoles.Operations, AppRoles.Reception];
    private static readonly string[] ManageRoles = [AppRoles.Admin, AppRoles.Operations];

    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly IFileStorage _storage;
    private readonly IImageProcessor _images;
    private readonly UploadOptions _uploadOptions;
    private readonly CarStatusService _carStatus;

    public FleetService(
        IDbContextFactory<AppDbContext> contextFactory,
        ICurrentUser currentUser,
        IClock clock,
        IFileStorage storage,
        IImageProcessor images,
        IOptions<UploadOptions> uploadOptions,
        CarStatusService carStatus)
    {
        _carStatus = carStatus;
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _clock = clock;
        _storage = storage;
        _images = images;
        _uploadOptions = uploadOptions.Value;
    }

    public bool CanManage => ManageRoles.Any(_currentUser.IsInRole);

    private bool CanView => ViewRoles.Any(_currentUser.IsInRole);

    // ---------- Categories ----------

    public async Task<Result<IReadOnlyList<CategoryListDto>>> ListCategoriesAsync()
    {
        if (!CanView)
        {
            return Result<IReadOnlyList<CategoryListDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var list = await db.CarCategories.AsNoTracking()
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id) // newest first (UI guidelines §5)
            .Select(c => new CategoryListDto(c.Id, c.NameAr, c.NameEn, c.Slug, c.DepositAmount, c.Cars.Count(car => car.IsActive)))
            .ToListAsync();
        return list;
    }

    public async Task<IReadOnlyList<CategoryOptionDto>> CategoryOptionsAsync()
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        return await db.CarCategories.AsNoTracking()
            .OrderBy(c => c.NameEn)
            .Select(c => new CategoryOptionDto(c.Id, c.NameAr, c.NameEn))
            .ToListAsync();
    }

    public async Task<Result<CategoryEditDto>> GetCategoryAsync(int id)
    {
        if (!CanView)
        {
            return Result<CategoryEditDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var dto = await db.CarCategories.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new CategoryEditDto
            {
                Id = c.Id,
                NameAr = c.NameAr,
                NameEn = c.NameEn,
                Slug = c.Slug,
                DepositAmount = c.DepositAmount,
                RowVersion = c.RowVersion,
            })
            .SingleOrDefaultAsync();
        return dto is null ? Result<CategoryEditDto>.Failure(CommonErrors.NotFound) : dto;
    }

    public async Task<Result<int>> SaveCategoryAsync(CategoryEditDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (!CanManage)
        {
            return Result<int>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        CarCategory category;
        if (dto.Id == 0)
        {
            category = new CarCategory();
            db.CarCategories.Add(category);
        }
        else
        {
            var found = await db.CarCategories.SingleOrDefaultAsync(c => c.Id == dto.Id);
            if (found is null)
            {
                return Result<int>.Failure(CommonErrors.NotFound); // deleted meanwhile, e.g. in another tab
            }

            category = found;
            db.Entry(category).Property(c => c.RowVersion).OriginalValue = dto.RowVersion;
        }

        // D48: stable slug. Empty on create = generated from the English name (made unique);
        // empty on edit = unchanged, so renaming a category never breaks shared links.
        var requested = dto.Slug?.Trim().ToLowerInvariant();
        string slug;
        if (string.IsNullOrEmpty(requested))
        {
            slug = dto.Id == 0
                ? await UniqueSlugAsync(db.CarCategories.Select(c => c.Slug), Slugs.FromName(dto.NameEn, "category"))
                : category.Slug;
        }
        else
        {
            if (!Slugs.IsValid(requested))
            {
                return Result<int>.Failure(FleetErrors.InvalidSlug, nameof(dto.Slug));
            }

            if (await db.CarCategories.AnyAsync(c => c.Slug == requested && c.Id != dto.Id))
            {
                return Result<int>.Failure(FleetErrors.DuplicateSlug, nameof(dto.Slug));
            }

            slug = requested;
        }

        category.NameAr = dto.NameAr.Trim();
        category.NameEn = dto.NameEn.Trim();
        category.Slug = slug;
        category.DepositAmount = dto.DepositAmount;

        return await SaveAsync(db, () => category.Id, onUniqueViolation: FleetErrors.DuplicateSlug);
    }

    /// <summary>"economy", then "economy-2", "economy-3"... among the non-deleted rows' slugs.</summary>
    private static async Task<string> UniqueSlugAsync(IQueryable<string> slugs, string baseSlug)
    {
        var taken = await slugs
            .Where(s => s == baseSlug || s.StartsWith(baseSlug + "-"))
            .ToListAsync();

        if (!taken.Contains(baseSlug))
        {
            return baseSlug;
        }

        var n = 2;
        while (taken.Contains($"{baseSlug}-{n}"))
        {
            n++;
        }

        return $"{baseSlug}-{n}";
    }

    /// <summary>Soft delete; blocked while non-deleted cars use the category.</summary>
    public async Task<Result> DeleteCategoryAsync(int id)
    {
        if (!CanManage)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var category = await db.CarCategories.SingleOrDefaultAsync(c => c.Id == id);
        if (category is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        if (await db.Cars.AnyAsync(c => c.CategoryId == id))
        {
            return Result.Failure(FleetErrors.CategoryInUse);
        }

        db.CarCategories.Remove(category);
        await db.SaveChangesAsync();
        return Result.Success();
    }

    // ---------- Cars ----------

    public async Task<Result<PagedResult<CarListDto>>> ListCarsAsync(CarFilterDto filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!CanView)
        {
            return Result<PagedResult<CarListDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var query = db.Cars.AsNoTracking();

        if (!filter.IncludeRetired)
        {
            query = query.Where(c => c.IsActive);
        }

        if (filter.CategoryId is int categoryId)
        {
            query = query.Where(c => c.CategoryId == categoryId);
        }

        if (filter.Status is CarStatus status)
        {
            query = query.Where(c => c.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            var plate = Car.NormalizePlate(term);
            var key = ArabicSearch.Normalize(term); // D68
            query = query.Where(c => c.NormalizedPlate.Contains(plate) || c.SearchText.Contains(key));
        }

        return await CarSort.PageAsync(query, filter.Page, c => new CarListDto(
                c.Id,
                c.PlateNumber,
                c.Make,
                c.Model,
                c.Year,
                c.Color,
                c.Category!.NameAr,
                c.Category.NameEn,
                c.DailyPrice,
                c.Status,
                c.IsActive,
                c.Images.Where(i => i.IsPrimary).Select(i => i.ThumbnailPath).FirstOrDefault()));
    }

    /// <summary>Sortable columns of the cars list (D69); newest created first by default (UI guidelines §5).</summary>
    public static SortMap<Car> CarSort { get; } =
        new SortMap<Car>(q => q.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id), q => q.ThenBy(c => c.Id))
            .Add("plate", c => c.PlateNumber)
            .Add("car", c => c.Make + " " + c.Model)
            .Add("price", c => c.DailyPrice)
            .Add("status", c => c.Status);

    public async Task<Result<CarEditDto>> GetCarAsync(int id)
    {
        if (!CanView)
        {
            return Result<CarEditDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var dto = await db.Cars.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new CarEditDto
            {
                Id = c.Id,
                PlateNumber = c.PlateNumber,
                Make = c.Make,
                Model = c.Model,
                Year = c.Year,
                Color = c.Color,
                CategoryId = c.CategoryId,
                DailyPrice = c.DailyPrice,
                Mileage = c.Mileage,
                Status = c.Status,
                IsActive = c.IsActive,
                IsFeatured = c.IsFeatured,
                Slug = c.Slug,
                RowVersion = c.RowVersion,
                Images = c.Images
                    .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                    .Select(i => new CarImageDto(i.Id, i.Path, i.ThumbnailPath, i.IsPrimary, i.SortOrder))
                    .ToList(),
            })
            .SingleOrDefaultAsync();
        return dto is null ? Result<CarEditDto>.Failure(CommonErrors.NotFound) : dto;
    }

    public async Task<Result<int>> SaveCarAsync(CarEditDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (!CanManage)
        {
            return Result<int>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        Car car;
        if (dto.Id == 0)
        {
            car = new Car();
            db.Cars.Add(car);
        }
        else
        {
            var found = await db.Cars.SingleOrDefaultAsync(c => c.Id == dto.Id);
            if (found is null)
            {
                return Result<int>.Failure(CommonErrors.NotFound); // deleted meanwhile, e.g. in another tab
            }

            car = found;
            db.Entry(car).Property(c => c.RowVersion).OriginalValue = dto.RowVersion;
        }

        var errors = new List<Error>();

        var normalizedPlate = Car.NormalizePlate(dto.PlateNumber);
        if (await db.Cars.AnyAsync(c => c.NormalizedPlate == normalizedPlate && c.Id != dto.Id))
        {
            errors.Add(new Error(FleetErrors.DuplicatePlate, nameof(dto.PlateNumber)));
        }

        if (!await db.CarCategories.AnyAsync(c => c.Id == dto.CategoryId))
        {
            errors.Add(new Error(FleetErrors.CategoryNotFound, nameof(dto.CategoryId)));
        }

        // Instructions §3: 1990 to next year, in company-local time (D52).
        if (dto.Year < 1990 || dto.Year > _clock.Today.Year + 1)
        {
            errors.Add(new Error(FleetErrors.YearOutOfRange, nameof(dto.Year)));
        }

        // D32: staff set only Available/OutOfService; Booked/Rented/Maintenance come from the system.
        var statusChanged = dto.Id == 0 || car.Status != dto.Status;
        if (statusChanged && dto.Status is not (CarStatus.Available or CarStatus.OutOfService))
        {
            errors.Add(new Error(FleetErrors.StatusNotEditable, nameof(dto.Status)));
        }

        // D48: stable public slug. Empty on create = generated from make, model and year (made unique); empty on
        // edit = unchanged, so editing a car never breaks shared links.
        var requestedSlug = dto.Slug?.Trim().ToLowerInvariant();
        string? slug = null;
        if (!string.IsNullOrEmpty(requestedSlug))
        {
            if (!Slugs.IsValid(requestedSlug))
            {
                errors.Add(new Error(FleetErrors.InvalidSlug, nameof(dto.Slug)));
            }
            else if (await db.Cars.AnyAsync(c => c.Slug == requestedSlug && c.Id != dto.Id))
            {
                errors.Add(new Error(FleetErrors.DuplicateSlug, nameof(dto.Slug)));
            }
            else
            {
                slug = requestedSlug;
            }
        }

        if (errors.Count > 0)
        {
            return Result<int>.Failure(errors);
        }

        car.Slug = slug
            ?? (dto.Id == 0 || car.Slug.Length == 0
                ? await UniqueSlugAsync(db.Cars.Select(c => c.Slug), CarSlug(dto.Make, dto.Model, dto.Year))
                : car.Slug);
        car.SetPlate(dto.PlateNumber);
        car.Make = dto.Make.Trim();
        car.Model = dto.Model.Trim();
        car.Year = dto.Year;
        car.Color = dto.Color is CarColor color && Enum.IsDefined(color) ? color : null;
        car.CategoryId = dto.CategoryId;
        car.DailyPrice = dto.DailyPrice;
        car.Mileage = dto.Mileage;
        car.Status = dto.Status;
        car.IsActive = dto.IsActive;
        car.IsFeatured = dto.IsFeatured;

        Result<int> saved;
        try
        {
            saved = await SaveAsync(db, () => car.Id, onUniqueViolation: FleetErrors.DuplicatePlate);
        }
        catch (DbUpdateException ex) when (SqlErrors.IsUniqueViolation(ex, CarSlugIndex))
        {
            saved = Result<int>.Failure(FleetErrors.DuplicateSlug, nameof(dto.Slug)); // raced past the check above
        }

        if (saved.IsSuccess && statusChanged && dto.Status == CarStatus.Available)
        {
            // Back from OutOfService: the display status follows bookings and maintenance again (D32).
            await _carStatus.RefreshAsync(saved.Value);
        }

        return saved;
    }

    /// <summary>"toyota-corolla-2024"; "car-2024" when the make and model have no Latin letters or digits.</summary>
    public static string CarSlug(string make, string model, int year)
    {
        var name = Slugs.FromName($"{make} {model}", "car");
        if (name.Length > Slugs.MaxLength - 12)
        {
            name = name[..(Slugs.MaxLength - 12)].TrimEnd('-'); // room for the year and a "-n" suffix
        }

        return $"{name}-{year}";
    }

    private const string CarSlugIndex = "IX_Cars_Slug";

    /// <summary>Soft delete with the images (D8); blocked when the car has any booking or maintenance record.</summary>
    public async Task<Result> DeleteCarAsync(int id)
    {
        if (!CanManage)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var car = await db.Cars.Include(c => c.Images).SingleOrDefaultAsync(c => c.Id == id);
        if (car is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        // Bookings are history: a car with any booking is kept (retire it with IsActive = false instead).
        if (await db.Bookings.AnyAsync(b => b.CarId == id))
        {
            return Result.Failure(FleetErrors.CarHasBookings);
        }

        if (await db.MaintenanceRecords.AnyAsync(m => m.CarId == id))
        {
            return Result.Failure(FleetErrors.CarHasMaintenance);
        }

        if (await db.Incidents.AnyAsync(i => i.CarId == id))
        {
            return Result.Failure(FleetErrors.CarHasIncidents);
        }

        // D8: child rows are soft deleted too.
        db.CarImages.RemoveRange(car.Images);
        db.Cars.Remove(car);
        await db.SaveChangesAsync();
        return Result.Success();
    }

    // ---------- Images ----------

    /// <summary>Validates, re-encodes (1600 px + 400 px thumbnail, webp) and stores a car image (D17).</summary>
    /// <param name="content">Seekable stream with the whole upload.</param>
    public async Task<Result<CarImageDto>> AddImageAsync(int carId, Stream content, CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return Result<CarImageDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        if (!await db.Cars.AnyAsync(c => c.Id == carId, cancellationToken))
        {
            return Result<CarImageDto>.Failure(CommonErrors.NotFound);
        }

        var existing = await db.CarImages.Where(i => i.CarId == carId).ToListAsync(cancellationToken);
        if (existing.Count >= _uploadOptions.MaxImagesPerCar)
        {
            return Result<CarImageDto>.Failure(UploadErrors.TooManyImages);
        }

        var header = await UploadRules.ReadHeaderAsync(content, cancellationToken);
        var check = UploadRules.Validate(UploadKind.CarImage, content.Length, header, _uploadOptions);
        if (check.IsFailure)
        {
            return Result<CarImageDto>.FromFailure(check);
        }

        var large = await _images.ToWebpAsync(content, ImageSizes.CarImageMax, cancellationToken);
        if (large.IsFailure)
        {
            return Result<CarImageDto>.FromFailure(large);
        }

        content.Position = 0;
        var thumb = await _images.ToWebpAsync(content, ImageSizes.CarThumbnailMax, cancellationToken);
        if (thumb.IsFailure)
        {
            return Result<CarImageDto>.FromFailure(thumb);
        }

        var path = await _storage.SaveAsync(StorageArea.Public, new MemoryStream(large.Value.Bytes), ".webp", cancellationToken);
        var thumbPath = await _storage.SaveAsync(StorageArea.Public, new MemoryStream(thumb.Value.Bytes), ".webp", cancellationToken);

        var image = new CarImage
        {
            CarId = carId,
            Path = path,
            ThumbnailPath = thumbPath,
            Width = large.Value.Width,
            Height = large.Value.Height,
            IsPrimary = existing.Count == 0,
            SortOrder = existing.Count == 0 ? 0 : existing.Max(i => i.SortOrder) + 1,
        };
        db.CarImages.Add(image);
        await db.SaveChangesAsync(cancellationToken);
        return new CarImageDto(image.Id, image.Path, image.ThumbnailPath, image.IsPrimary, image.SortOrder);
    }

    public async Task<Result> SetPrimaryImageAsync(int imageId)
    {
        if (!CanManage)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var image = await db.CarImages.SingleOrDefaultAsync(i => i.Id == imageId);
        if (image is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        var siblings = await db.CarImages.Where(i => i.CarId == image.CarId).ToListAsync();
        foreach (var sibling in siblings)
        {
            sibling.IsPrimary = sibling.Id == imageId;
        }

        await db.SaveChangesAsync();
        return Result.Success();
    }

    /// <summary>Moves an image one place earlier (-1) or later (+1) in the gallery order.</summary>
    public async Task<Result> MoveImageAsync(int imageId, int direction)
    {
        if (!CanManage)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var image = await db.CarImages.SingleOrDefaultAsync(i => i.Id == imageId);
        if (image is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        var ordered = await db.CarImages.Where(i => i.CarId == image.CarId)
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync();
        var index = ordered.FindIndex(i => i.Id == imageId);
        var target = index + Math.Sign(direction);
        if (target >= 0 && target < ordered.Count)
        {
            (ordered[index], ordered[target]) = (ordered[target], ordered[index]);
        }

        for (var i = 0; i < ordered.Count; i++)
        {
            ordered[i].SortOrder = i;
        }

        await db.SaveChangesAsync();
        return Result.Success();
    }

    /// <summary>Soft deletes an image (the file stays, D8); the next image becomes primary if needed.</summary>
    public async Task<Result> DeleteImageAsync(int imageId)
    {
        if (!CanManage)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var image = await db.CarImages.SingleOrDefaultAsync(i => i.Id == imageId);
        if (image is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        db.CarImages.Remove(image);
        if (image.IsPrimary)
        {
            var next = await db.CarImages
                .Where(i => i.CarId == image.CarId && i.Id != imageId)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                .FirstOrDefaultAsync();
            if (next is not null)
            {
                next.IsPrimary = true;
            }
        }

        await db.SaveChangesAsync();
        return Result.Success();
    }

    private static async Task<Result<int>> SaveAsync(AppDbContext db, Func<int> id, string? onUniqueViolation = null)
    {
        try
        {
            await db.SaveChangesAsync();
            return id();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<int>.Failure(CommonErrors.ConcurrencyConflict);
        }
        catch (DbUpdateException ex) when (onUniqueViolation is not null && SqlErrors.IsUniqueViolation(ex) && !SqlErrors.IsUniqueViolation(ex, CarSlugIndex))
        {
            // Two saves raced past the duplicate check; the filtered unique index caught it.
            return Result<int>.Failure(onUniqueViolation);
        }
    }
}
