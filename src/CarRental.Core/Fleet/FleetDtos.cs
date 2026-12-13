using CarRental.Core.Common;
using CarRental.Core.Common.Validation;

namespace CarRental.Core.Fleet;

public sealed record CategoryListDto(int Id, string NameAr, string NameEn, string Slug, decimal DepositAmount, int CarCount);

public class CategoryEditDto
{
    /// <summary>0 for a new category.</summary>
    public int Id { get; set; }

    [RequiredField]
    [TextLength(100)]
    public string NameAr { get; set; } = string.Empty;

    [RequiredField]
    [TextLength(100)]
    public string NameEn { get; set; } = string.Empty;

    /// <summary>Empty = generated from the English name on create, kept unchanged on edit.</summary>
    [TextLength(100)]
    public string? Slug { get; set; }

    [RangeField(0d, 10_000_000d)]
    public decimal DepositAmount { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

public sealed record CategoryOptionDto(int Id, string NameAr, string NameEn);

public sealed class CarFilterDto
{
    public string? Search { get; set; }

    public int? CategoryId { get; set; }

    public CarStatus? Status { get; set; }

    /// <summary>Retired cars (IsActive = false) are hidden unless asked for (D32).</summary>
    public bool IncludeRetired { get; set; }

    public PageRequest Page { get; set; } = new();
}

public sealed record CarListDto(
    int Id,
    string PlateNumber,
    string Make,
    string Model,
    int Year,
    CarColor? Color,
    string CategoryNameAr,
    string CategoryNameEn,
    decimal DailyPrice,
    CarStatus Status,
    bool IsActive,
    string? ThumbnailPath);

public class CarEditDto
{
    /// <summary>0 for a new car.</summary>
    public int Id { get; set; }

    [RequiredField]
    [TextLength(20)]
    public string PlateNumber { get; set; } = string.Empty;

    [RequiredField]
    [TextLength(50)]
    public string Make { get; set; } = string.Empty;

    [RequiredField]
    [TextLength(50)]
    public string Model { get; set; } = string.Empty;

    [RangeField(1990, 2100)]
    public int Year { get; set; }

    public CarColor? Color { get; set; }

    [RangeField(1, int.MaxValue)]
    public int CategoryId { get; set; }

    [RangeField(0.01d, 10_000_000d)]
    public decimal DailyPrice { get; set; }

    [RangeField(0, 10_000_000)]
    public int Mileage { get; set; }

    public CarStatus Status { get; set; } = CarStatus.Available;

    public bool IsActive { get; set; } = true;

    /// <summary>On the public home page (D64).</summary>
    public bool IsFeatured { get; set; }

    /// <summary>Public link name (<c>/book/{slug}</c>, D48). Empty = generated from make, model and year on create, kept unchanged on edit.</summary>
    [TextLength(100)]
    public string? Slug { get; set; }

    public byte[] RowVersion { get; set; } = [];

    /// <summary>Read only on the form; managed by the image actions.</summary>
    public List<CarImageDto> Images { get; set; } = [];
}

public sealed record CarImageDto(int Id, string Path, string ThumbnailPath, bool IsPrimary, int SortOrder);

/// <summary>Public listing card (D64: Static SSR page, D1). Mileage in km.</summary>
public sealed record PublicCarDto(
    int Id,
    string Make,
    string Model,
    int Year,
    string CategoryNameAr,
    string CategoryNameEn,
    decimal DailyPrice,
    decimal DepositAmount,
    string? ThumbnailPath,
    CarColor? Color,
    int Mileage,
    string Slug);
