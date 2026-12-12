using CarRental.Core.Common;

namespace CarRental.Core.Fleet;

public enum CarStatus
{
    Available,
    Booked,
    Rented,
    Maintenance,
    OutOfService,
}

/// <summary>Fixed car colors, stored by name and shown through the resources (<c>CarColor_{name}</c>, ar/en).</summary>
public enum CarColor
{
    White,
    Black,
    Silver,
    Gray,
    Red,
    Blue,
    Green,
    Beige,
    Brown,
    Other,
}

/// <summary>Car category with names in both languages (D21) and its fixed security deposit (D40).</summary>
public class CarCategory : BaseEntity<int>
{
    public string NameAr { get; set; } = string.Empty;

    public string NameEn { get; set; } = string.Empty;

    /// <summary>Stable, unique URL key for the public filter (D48); generated from the English name, editable.</summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>Held security deposit, may be 0; copied to the booking at creation (D11, D40).</summary>
    public decimal DepositAmount { get; set; }

    public List<Car> Cars { get; set; } = [];
}

/// <summary>
/// A fleet car (D32). <see cref="IsActive"/> = false means retired (hidden everywhere);
/// <see cref="CarStatus.OutOfService"/> means temporarily unavailable (staff only, not bookable).
/// </summary>
public class Car : BaseEntity<int>
{
    public string PlateNumber { get; private set; } = string.Empty;

    /// <summary>Trimmed, spaces removed, upper-invariant; carries the filtered unique index.</summary>
    public string NormalizedPlate { get; private set; } = string.Empty;

    private string _make = string.Empty;
    private string _model = string.Empty;

    public string Make
    {
        get => _make;
        set
        {
            _make = value;
            SearchText = CarRental.Core.Common.ArabicSearch.Normalize($"{_make} {_model}");
        }
    }

    public string Model
    {
        get => _model;
        set
        {
            _model = value;
            SearchText = CarRental.Core.Common.ArabicSearch.Normalize($"{_make} {_model}");
        }
    }

    /// <summary>Search key of "Make Model" (D68, <see cref="CarRental.Core.Common.ArabicSearch"/>), kept in step by the setter.</summary>
    public string SearchText { get; private set; } = string.Empty;

    public int Year { get; set; }

    public CarColor? Color { get; set; }

    public int CategoryId { get; set; }

    public CarCategory? Category { get; set; }

    public decimal DailyPrice { get; set; }

    public int Mileage { get; set; }

    public CarStatus Status { get; set; } = CarStatus.Available;

    public bool IsActive { get; set; } = true;

    /// <summary>Shown in the "Featured" section of the public home page (D64).</summary>
    public bool IsFeatured { get; set; }

    /// <summary>
    /// Stable public name of the car in links (<c>/book/toyota-corolla-2024</c>, D48): generated once from make, model
    /// and year, unique among non-deleted cars, editable by staff; never the id.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    public List<CarImage> Images { get; set; } = [];

    public void SetPlate(string plate)
    {
        PlateNumber = plate.Trim();
        NormalizedPlate = NormalizePlate(plate);
    }

    public static string NormalizePlate(string? plate) =>
        string.Concat((plate ?? string.Empty).Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
}

/// <summary>Public gallery image (D12): webp re-encoded at most 1600 px plus a 400 px thumbnail (D17).</summary>
public class CarImage : BaseEntity<int>
{
    public int CarId { get; set; }

    public Car? Car { get; set; }

    /// <summary>Public storage path of the large image.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Public storage path of the listing thumbnail.</summary>
    public string ThumbnailPath { get; set; } = string.Empty;

    /// <summary>Size in pixels of the large image (D71); null for images stored before sizes were recorded.</summary>
    public int? Width { get; set; }

    public int? Height { get; set; }

    public bool IsPrimary { get; set; }

    public int SortOrder { get; set; }
}
