using CarRental.Core.Customers;
using CarRental.Core.Fleet;
using CarRental.Core.Users;

namespace CarRental.Core.Demo;

/// <summary>
/// Fixed demo content (D53): the fictional company, categories, car details by make and model, customers
/// and one account per role. All names, phones, emails and document numbers are made up; emails use the
/// reserved example.com domain.
/// </summary>
internal static class DemoCatalog
{
    public const string EmailDomain = "example.com";

    public const string Economy = "economy";
    public const string Suv = "suv";
    public const string Luxury = "luxury";

    public sealed record CategorySpec(string Key, string NameAr, string NameEn, decimal Deposit);

    /// <summary>A demo car; <see cref="Featured"/> puts it in the home page "Featured" section (D64).</summary>
    public sealed record CarSpec(string Key, string Folder, int Year, CarColor Color, string Category, decimal DailyPrice, string Plate, int Mileage, bool Featured = false);

    public sealed record CustomerSpec(string FullName, string Phone, string Email, string? NationalId, string? LicenseNumber, int? LicenseYearsLeft, string Language);

    public sealed record StaffSpec(string Role, string Email, string FullName);

    public static readonly IReadOnlyList<CategorySpec> Categories =
    [
        new(Economy, "اقتصادية", "Economy", 3000m),
        new(Suv, "دفع رباعي", "SUV", 5000m),
        new(Luxury, "فاخرة", "Luxury", 10000m),
    ];

    /// <summary>
    /// Details per car, matched on the lower-case "make model" parsed from the folder name. <see cref="CarSpec.Folder"/>
    /// is the placeholder name used when the photo folder is empty. The folder year wins over <see cref="CarSpec.Year"/>.
    /// </summary>
    public static readonly IReadOnlyList<CarSpec> Cars =
    [
        new("mg 5", "MG5", 2024, CarColor.Red, Economy, 1100m, "م ل ك 6290", 12700),
        new("hyundai elantra ad", "Hyundai_Elantra_AD", 2022, CarColor.Silver, Economy, 1300m, "س ع د 3175", 42300),
        new("toyota corolla", "Toyota_Corolla", 2024, CarColor.White, Economy, 1500m, "ر ص ن 4821", 18500, Featured: true),
        new("mg hs", "MG_HS_2025", 2025, CarColor.Gray, Suv, 2200m, "ب ه و 7034", 8600, Featured: true),
        new("opel grandland", "Opel_Grandland_2024", 2024, CarColor.Blue, Suv, 2500m, "ط ف ق 1586", 21400),
        new("jetour x90 plus", "Jetour_X90_Plus_2026", 2026, CarColor.Black, Suv, 3200m, "ج ن ي 9402", 3200, Featured: true),
        new("bmw 320i", "BMW_320i_2024", 2024, CarColor.White, Luxury, 4000m, "ل ر س 2648", 15800, Featured: true),
        new("mercedes c200 amg", "Mercedes_C200_AMG_2023", 2023, CarColor.Black, Luxury, 4500m, "ع م ر 5317", 27900),
    ];

    /// <summary>Customer 0 is the demo renter account; 9 is blacklisted; 10 has no license data yet.</summary>
    public static readonly IReadOnlyList<CustomerSpec> Customers =
    [
        new("محمد عبد الرحمن", "01000000101", $"demo-customer@{EmailDomain}", "29003150100113", "DL-480213", 3, Languages.Arabic),
        new("أحمد السيد", "01000000102", $"ahmed.elsayed@{EmailDomain}", "28807220100225", "DL-391847", 2, Languages.Arabic),
        new("سارة محمود", "01000000103", $"sara.mahmoud@{EmailDomain}", "29511040100348", "DL-562094", 4, Languages.Arabic),
        new("Karim Hassan", "01000000104", $"karim.hassan@{EmailDomain}", "29201180100451", "DL-617385", 5, Languages.English),
        new("منى إبراهيم", "01000000105", $"mona.ibrahim@{EmailDomain}", "28509300100562", "DL-728406", 1, Languages.Arabic),
        new("عمر فاروق", "01000000106", $"omar.farouk@{EmailDomain}", "29706120100674", "DL-839517", 3, Languages.Arabic),
        new("ياسمين عادل", "01000000107", $"yasmin.adel@{EmailDomain}", "29902250100785", "DL-940628", 2, Languages.Arabic),
        new("Khaled Mostafa", "01000000108", $"khaled.mostafa@{EmailDomain}", "28412050100896", "DL-151739", 4, Languages.English),
        new("نورهان سامي", "01000000109", $"nourhan.samy@{EmailDomain}", "30008170100917", "DL-262840", 5, Languages.Arabic),
        new("طارق جمال", "01000000110", $"tarek.gamal@{EmailDomain}", "28603110101028", "DL-373951", 2, Languages.Arabic),
        new("هدى رمضان", "01000000111", $"hoda.ramadan@{EmailDomain}", null, null, null, Languages.Arabic),
    ];

    public static readonly IReadOnlyList<StaffSpec> Staff =
    [
        new(AppRoles.Admin, $"demo-admin@{EmailDomain}", "أحمد ناصر"),
        new(AppRoles.Operations, $"demo-operations@{EmailDomain}", "محمود شريف"),
        new(AppRoles.Accountant, $"demo-accountant@{EmailDomain}", "رانيا فؤاد"),
        new(AppRoles.Reception, $"demo-reception@{EmailDomain}", "هبة علي"),
    ];

    /// <summary>Every seeded login: one per staff role and the demo renter.</summary>
    public static readonly IReadOnlySet<string> AccountEmails =
        Staff.Select(s => s.Email).Append(Customers[0].Email).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public const string CompanyNameAr = "تأجير السيارات — نسخة تجريبية";
    public const string CompanyNameEn = "Car Rental — Demo";
    public const string CompanyPhone = "01000000100";
    public const string CompanyEmail = $"info@{EmailDomain}";
    public const string CompanyAddress = "عنوان تجريبي، القاهرة";
    public const string TaxRegistrationNumber = "000-000-000";
}
