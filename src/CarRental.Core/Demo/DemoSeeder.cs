using System.Globalization;
using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Data.Seed;
using CarRental.Core.Fleet;
using CarRental.Core.Handovers;
using CarRental.Core.Maintenance;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CarRental.Core.Demo;

/// <summary>
/// Demo data behind <c>Demo:Seed</c> (D53): settings, one account per role, categories, cars with photos,
/// customers, and bookings in every status with their invoices and payments. Everything goes through the
/// Core services, as the user who would do it, at the moment it would happen (<see cref="DemoTimeProvider"/>),
/// so every status, invoice and payment follows the real rules. Runs only on a database without business
/// data and marks it as a demo database when done.
/// </summary>
public sealed class DemoSeeder
{
    public const string SeedFlag = "Demo:Seed";
    public const string ResetFlag = "Demo:ResetDaily";
    public const string PasswordKey = "Demo:Password";

    /// <summary>AppSetting written when the seed finishes; the daily reset only touches a database that has it.</summary>
    public const string MarkerKey = "Demo.SeededAt";

    private const decimal AdvancePercent = 30m;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DemoSeeder> _logger;

    private readonly List<(DateTimeOffset At, int Order, string Name, Func<Task> Run)> _steps = [];
    private readonly Dictionary<string, DemoUser> _staff = new(StringComparer.Ordinal);
    private readonly List<int> _cars = [];
    private readonly List<int> _customers = [];
    private DemoTimeProvider _time = null!;
    private IClock _clock = null!;
    private DateOnly _today;
    private DemoUser _renter = null!;

    public DemoSeeder(IServiceScopeFactory scopeFactory, IConfiguration configuration, ILogger<DemoSeeder> logger)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
    }

    public static bool IsEnabled(IConfiguration configuration) => configuration.GetValue<bool>(SeedFlag);

    /// <summary>True when the connected database was filled by the demo seed.</summary>
    public static Task<bool> IsDemoDatabaseAsync(AppDbContext db, CancellationToken cancellationToken = default) =>
        db.AppSettings.IgnoreQueryFilters().AnyAsync(s => s.Key == MarkerKey, cancellationToken);

    /// <summary>
    /// Why the seed cannot fill this database, or null when it can (empty) or already did (marker). Accounts and
    /// categories count too: they are the first things a seed that stopped part way leaves behind.
    /// </summary>
    public static async Task<string?> LeftoverDataRefusalAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        if (await IsDemoDatabaseAsync(db, cancellationToken))
        {
            return null;
        }

        var staffEmails = DemoCatalog.Staff.Select(s => s.Email).ToList();
        var hasData = await db.Cars.IgnoreQueryFilters().AnyAsync(cancellationToken)
            || await db.Customers.IgnoreQueryFilters().AnyAsync(cancellationToken)
            || await db.Bookings.IgnoreQueryFilters().AnyAsync(cancellationToken)
            || await db.CarCategories.IgnoreQueryFilters().AnyAsync(cancellationToken)
            || await db.Users.AnyAsync(u => u.Email != null && staffEmails.Contains(u.Email), cancellationToken);
        return hasData
            ? $"{SeedFlag} is on, but this database has data and no finished demo seed (AppSetting {MarkerKey} is missing). " +
              "Either an earlier demo seed stopped part way (its error is in the log of that start), or this is not a demo database. " +
              $"For the demo: fix that error, replace the database with an empty one, and start again. For any other site: turn {SeedFlag} off. Nothing was changed (D53)."
            : null;
    }

    /// <returns>True when demo data was created; false when the flag is off, data exists or the password is missing.</returns>
    /// <remarks>
    /// Runs inside <see cref="DemoSeedScope"/>: every email the services write meanwhile is stored as sent and marked
    /// as demo seed, without going out, so a nightly reset uses no mail quota (D53). Reminders already due for the
    /// seeded bookings are written here too, so the worker does not send them afterwards.
    /// </remarks>
    public async Task<bool> SeedAsync(CancellationToken cancellationToken = default)
    {
        DemoSeedScope.Set(true);
        try
        {
            return await SeedInScopeAsync(cancellationToken);
        }
        finally
        {
            DemoSeedScope.Set(false);
        }
    }

    private async Task<bool> SeedInScopeAsync(CancellationToken cancellationToken)
    {
        if (!IsEnabled(_configuration))
        {
            return false;
        }

        var password = _configuration[PasswordKey];
        if (string.IsNullOrWhiteSpace(password))
        {
            _logger.LogWarning("{Flag} is on but {Password} is not set; demo data not seeded", SeedFlag, PasswordKey);
            return false;
        }

        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            _time = scope.ServiceProvider.GetRequiredService<TimeProvider>() as DemoTimeProvider
                ?? throw new InvalidOperationException($"{SeedFlag} needs the {nameof(DemoTimeProvider)} registered as the TimeProvider.");
            _clock = scope.ServiceProvider.GetRequiredService<IClock>();

            // The demo settings take online payment after confirmation, which needs a gateway (D34: the fake one).
            if (!scope.ServiceProvider.GetServices<IPaymentGateway>().Any())
            {
                _logger.LogWarning("{Flag} is on but no payment gateway is configured (Payments:Gateway = Fake); demo data not seeded", SeedFlag);
                return false;
            }

            await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(cancellationToken);
            if (await IsDemoDatabaseAsync(db, cancellationToken))
            {
                return false;
            }

            if (await LeftoverDataRefusalAsync(db, cancellationToken) is { } refusal)
            {
                _logger.LogWarning("Demo data not seeded: {Reason}", refusal);
                return false;
            }
        }

        // Before anything is written, so an unreadable photo folder leaves no partial data.
        var folders = LoadFolders();

        _today = DateOnly.FromDateTime(_clock.ToLocal(_time.RealUtcNow).DateTime);
        try
        {
            // Accounts, settings, fleet and customers exist from the start of the demo history.
            _time.TravelTo(Instant(-50, 9));
            await SeedAccountsAsync(password);
            await SeedSettingsAsync();
            await SeedFleetAsync(folders);
            await SeedCustomersAsync();

            PlanBookings();
            await RunPlanAsync(cancellationToken);
        }
        finally
        {
            _time.TravelTo(null);
        }

        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<BookingService>().ExpireDueAsync(cancellationToken: cancellationToken);
            await scope.ServiceProvider.GetRequiredService<CarStatusService>().RefreshAllAsync(cancellationToken);
            await scope.ServiceProvider.GetRequiredService<BookingReminderService>().SendDueAsync(cancellationToken);

            await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(cancellationToken);
            db.AppSettings.Add(new AppSetting { Key = MarkerKey, Value = _clock.UtcNow.ToString("O", CultureInfo.InvariantCulture) });
            await db.SaveChangesAsync(cancellationToken);
        }

        _logger.LogInformation("Demo data seeded: {Cars} cars, {Customers} customers, {Steps} booking steps", _cars.Count, _customers.Count, _steps.Count);
        return true;
    }

    // ---------- accounts, settings, fleet, customers ----------

    private async Task SeedAccountsAsync(string password)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        foreach (var spec in DemoCatalog.Staff)
        {
            var user = await IdentitySeeder.CreateUserAsync(users, spec.Email, password, spec.FullName, spec.Role);
            _staff[spec.Role] = new DemoUser(user.Id, [spec.Role]);
        }
    }

    private async Task SeedSettingsAsync()
    {
        await AsAsync(Admin, async sp =>
        {
            var service = sp.GetRequiredService<SettingsService>();
            var dto = Must(await service.GetAsync(), "read settings");
            dto.TaxPercent = 14m;
            dto.DriverEnabled = true;
            dto.DriverDailyFee = 500m;
            dto.LateFeePerHour = 150m;
            dto.GraceMinutes = 60;
            dto.FreeCancellationHours = 24;
            dto.CancellationFeeMode = CancellationFeeMode.Percent;
            dto.CancellationFeeValue = 20m;
            dto.CancellationFeeTaxable = true;
            dto.ConfirmationMode = ConfirmationMode.Manual;
            dto.OnlinePaymentTiming = OnlinePaymentTiming.AfterConfirmation;
            dto.OnlinePaymentAmount = OnlinePaymentAmount.Advance;
            dto.AdvancePercent = AdvancePercent;
            dto.ConfirmedPaymentDueHours = 24;
            dto.CompanyNameAr = DemoCatalog.CompanyNameAr;
            dto.CompanyNameEn = DemoCatalog.CompanyNameEn;
            dto.CompanyPhone = DemoCatalog.CompanyPhone;
            dto.CompanyEmail = DemoCatalog.CompanyEmail;
            dto.CompanyAddress = DemoCatalog.CompanyAddress;
            dto.TaxRegistrationNumber = DemoCatalog.TaxRegistrationNumber;
            dto.OpsEmails = DemoCatalog.Staff.Single(s => s.Role == AppRoles.Operations).Email;
            Must(await service.SaveAsync(dto), "save settings");
        });
    }

    private async Task SeedFleetAsync(List<(DemoCarFolder Folder, DemoCarName Name)> folders)
    {
        await AsAsync(Operations, async sp =>
        {
            var fleet = sp.GetRequiredService<FleetService>();
            var categories = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var c in DemoCatalog.Categories)
            {
                categories[c.Key] = Must(await fleet.SaveCategoryAsync(new CategoryEditDto { NameAr = c.NameAr, NameEn = c.NameEn, DepositAmount = c.Deposit }), $"category {c.NameEn}");
            }

            var cars = new List<(int Id, decimal Price, string Name)>();
            var spare = 0;
            foreach (var (folder, name) in folders)
            {
                var key = CarKey(name);
                var spec = DemoCatalog.Cars.FirstOrDefault(s => s.Key == key);
                spare++;
                var carId = Must(await fleet.SaveCarAsync(new CarEditDto
                {
                    PlateNumber = spec?.Plate ?? $"د م و {1000 + spare}",
                    Make = name.Make,
                    Model = name.Model,
                    Year = name.Year ?? spec?.Year ?? _today.Year - 1,
                    Color = spec?.Color,
                    CategoryId = categories[spec?.Category ?? DemoCatalog.Economy],
                    DailyPrice = spec?.DailyPrice ?? 1000m,
                    Mileage = spec?.Mileage ?? 10000,
                    IsFeatured = spec?.Featured ?? false,
                }), $"car {folder.Name}");

                // The first file by name is added first and so becomes the primary photo.
                foreach (var photo in folder.Photos.OrderBy(p => p.FileName, StringComparer.OrdinalIgnoreCase))
                {
                    using var content = new MemoryStream();
                    await using (var source = photo.Open())
                    {
                        await source.CopyToAsync(content);
                    }

                    content.Position = 0;
                    var added = await fleet.AddImageAsync(carId, content);
                    if (added.IsFailure)
                    {
                        _logger.LogWarning("Demo photo {Folder}/{File} skipped: {Errors}", folder.Name, photo.FileName, Codes(added));
                    }
                }

                cars.Add((carId, spec?.DailyPrice ?? 1000m, $"{name.Make} {name.Model}"));
            }

            // Booking scenarios use car slots by price, cheapest first.
            _cars.AddRange(cars.OrderBy(c => c.Price).ThenBy(c => c.Name, StringComparer.Ordinal).Select(c => c.Id));
        });
    }

    private List<(DemoCarFolder Folder, DemoCarName Name)> LoadFolders()
    {
        using var scope = _scopeFactory.CreateScope();
        var source = scope.ServiceProvider.GetRequiredService<IDemoPhotoSource>();
        var result = new List<(DemoCarFolder, DemoCarName)>();
        var found = new HashSet<string>(StringComparer.Ordinal);
        var empty = new List<string>();
        foreach (var folder in source.Load(DemoCatalog.Cars.Select(c => c.Folder).ToList()).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            var name = DemoCarNames.Parse(folder.Name);
            if (name is null)
            {
                _logger.LogWarning("Demo photo folder {Folder} skipped: the name gives no make and model", folder.Name);
                continue;
            }

            found.Add(CarKey(name));
            if (folder.Photos.Count == 0)
            {
                empty.Add(folder.Name);
                continue;
            }

            result.Add((folder, name));
        }

        var missing = DemoCatalog.Cars.Where(c => !found.Contains(c.Key)).Select(c => c.Folder).ToList();
        if (missing.Count > 0)
        {
            _logger.LogWarning("Demo car folders missing: {Folders}. These cars, and the bookings that need them, are left out", string.Join(", ", missing));
        }

        if (empty.Count > 0)
        {
            _logger.LogWarning("Demo car folders without photos: {Folders}. These cars, and the bookings that need them, are left out", string.Join(", ", empty));
        }

        return result;
    }

    private static string CarKey(DemoCarName name) => $"{name.Make} {name.Model}".ToLowerInvariant();

    private async Task SeedCustomersAsync()
    {
        await AsAsync(Reception, async sp =>
        {
            var customers = sp.GetRequiredService<CustomerService>();
            foreach (var c in DemoCatalog.Customers)
            {
                _customers.Add(Must(await customers.SaveAsync(new CustomerEditDto
                {
                    FullName = c.FullName,
                    Phone = c.Phone,
                    Email = c.Email,
                    NationalId = c.NationalId,
                    LicenseNumber = c.LicenseNumber,
                    LicenseExpiry = c.LicenseYearsLeft is int years ? _today.AddYears(years).AddMonths(-2) : null,
                    PreferredLanguage = c.Language,
                }), $"customer {c.Email}"));
            }
        });

        // The demo renter registers with the email staff entered, so the account links to that customer (D15).
        var password = _configuration[PasswordKey]!;
        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var spec = DemoCatalog.Customers[0];
            var registered = Must(await scope.ServiceProvider.GetRequiredService<CustomerRegistrationService>().RegisterAsync(new RegisterCustomerDto
            {
                FullName = spec.FullName,
                Email = spec.Email,
                Phone = spec.Phone,
                Password = password,
                ConfirmPassword = password,
            }, spec.Language), "demo renter account");

            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByIdAsync(registered.UserId.ToString(CultureInfo.InvariantCulture))
                ?? throw new InvalidOperationException("Demo renter account not found after registration.");
            IdentitySeeder.Ensure(await users.ConfirmEmailAsync(user, await users.GenerateEmailConfirmationTokenAsync(user)), "confirm the demo renter email");
            _renter = new DemoUser(user.Id, [AppRoles.Customer]);
        }

        await AsAsync(Admin, async sp => Must(await sp.GetRequiredService<CustomerService>()
            .SetBlacklistAsync(_customers[9], true, "تأخر متكرر في إرجاع السيارات وعدم سداد المستحقات"), "blacklist"));
    }

    // ---------- bookings ----------

    /// <summary>
    /// One scenario per status and money case. Cars are slots by price (0 = cheapest); times are days from
    /// today at a company-local hour, or hours before now for today's steps. A scenario that uses any car slot
    /// that does not exist (fewer photo folders) is left out whole.
    /// </summary>
    private void PlanBookings()
    {
        var now = _time.RealUtcNow;

        // Completed, paid in full at booking, deposit given back.
        Scenario(slot: 2, customer: 1, created: Instant(-45, 11), pickup: Local(-44, 10), ret: Local(-41, 10), confirm: true, b =>
        {
            Step(Instant(-45, 11, 30), "pay in full", () => PayAsync(b, Reception, full: true, PaymentMethod.Cash));
            Step(Instant(-44, 10), "pickup", () => PickupAsync(b, PaymentMethod.Cash));
            Step(Instant(-41, 9, 30), "return", () => ReturnAsync(b, km: 640));
        });

        // Completed three hours late with extra charges: deposit applied, rest paid, then an invoice correction and a refund.
        Scenario(slot: 1, customer: 2, created: Instant(-38, 12), pickup: Local(-36, 10), ret: Local(-33, 10), confirm: true, b =>
        {
            Step(Instant(-38, 13), "pay advance by card", () => PayAsync(b, Accountant, full: false, PaymentMethod.Card));
            Step(Instant(-36, 10), "pickup", () => PickupAsync(b, PaymentMethod.Card));
            Step(Instant(-33, 13), "late return with extras", () => ReturnAsync(b, km: 910, extras:
            [
                new ExtraChargeDto { Description = "تنظيف داخلي", Amount = 300m },
                new ExtraChargeDto { Description = "تعبئة وقود", Amount = 450m },
            ]));
            Step(Instant(-33, 13, 30), "pay the balance", () => PayAsync(b, Reception, full: true, PaymentMethod.Cash));
            Step(Instant(-32, 11), "correct the invoice", () => CorrectInvoiceAsync(b, dropExtra: "تنظيف داخلي", reason: "رسوم التنظيف أضيفت بالخطأ"));
            Step(Instant(-32, 11, 30), "refund the overpayment", () => RefundAsync(b, PaymentMethod.Cash));
        });

        // Completed with damage: the return opens a repair, closed two days later.
        Scenario(slot: 0, customer: 3, created: Instant(-30, 15), pickup: Local(-29, 10), ret: Local(-27, 10), confirm: true, b =>
        {
            Step(Instant(-30, 15, 30), "pay in full", () => PayAsync(b, Reception, full: true, PaymentMethod.Cash));
            Step(Instant(-29, 10), "pickup", () => PickupAsync(b, PaymentMethod.Cash));
            Step(Instant(-27, 9, 30), "return damaged", () => ReturnAsync(b, km: 420, damage: "خدش في الباب الخلفي الأيمن",
                extras: [new ExtraChargeDto { Description = "إصلاح خدش الباب", Amount = 1200m }]));
            Step(Instant(-25, 16), "close the repair", () => CloseRepairAsync(b));
        });

        // Completed with a driver, paid by card.
        Scenario(slot: 7, customer: 4, created: Instant(-22, 10), pickup: Local(-20, 9), ret: Local(-18, 9), confirm: true, driver: true, setup: b =>
        {
            Step(Instant(-22, 11), "pay in full by card", () => PayAsync(b, Accountant, full: true, PaymentMethod.Card));
            Step(Instant(-20, 9), "pickup", () => PickupAsync(b, PaymentMethod.Card));
            Step(Instant(-18, 8, 30), "return", () => ReturnAsync(b, km: 380, refundMethod: PaymentMethod.Card));
        });

        // Completed after an extension during the rental.
        Scenario(slot: 5, customer: 5, created: Instant(-16, 10), pickup: Local(-15, 10), ret: Local(-12, 10), confirm: true, b =>
        {
            Step(Instant(-16, 10, 30), "pay in full", () => PayAsync(b, Reception, full: true, PaymentMethod.Cash));
            Step(Instant(-15, 10), "pickup", () => PickupAsync(b, PaymentMethod.Cash));
            Step(Instant(-13, 14), "extend two days", () => ExtendAsync(b, Local(-10, 10)));
            Step(Instant(-10, 9, 30), "pay the extension", () => PayAsync(b, Reception, full: true, PaymentMethod.Cash));
            Step(Instant(-10, 10), "return", () => ReturnAsync(b, km: 1150));
        });

        // Cancelled inside the fee window: cancellation fee invoice, the rest refunded.
        Scenario(slot: 4, customer: 6, created: Instant(-12, 12), pickup: Local(-9, 10), ret: Local(-7, 10), confirm: true, b =>
        {
            Step(Instant(-12, 12, 30), "pay in full", () => PayAsync(b, Reception, full: true, PaymentMethod.Cash));
            Step(Instant(-10, 18), "late cancellation", () => CancelAsync(b, Reception, "تغيّرت خطط السفر"));
            Step(Instant(-9, 11), "refund", () => RefundAsync(b, PaymentMethod.Cash));
        });

        // No-show: the fee is taken from the advance; the refund is still due.
        Scenario(slot: 3, customer: 7, created: Instant(-8, 11), pickup: Local(-7, 10), ret: Local(-5, 10), confirm: true, b =>
        {
            Step(Instant(-8, 11, 30), "pay advance", () => PayAsync(b, Reception, full: false, PaymentMethod.Cash));
            Step(Instant(-7, 12), "no-show", () => NoShowAsync(b));
        });

        // Confirmed but never paid: expires at the payment deadline and its invoice is voided.
        Scenario(slot: 6, customer: 8, created: Instant(-6, 10), pickup: Local(-3, 10), ret: Local(-1, 10), confirm: true, b =>
            Step(Instant(-5, 10, 30), "deadline passes", ExpireAsync));

        // Picked up by the demo renter, advance paid, balance still due.
        Scenario(slot: 2, customer: 0, created: Instant(-4, 10), pickup: Local(-2, 10), ret: Local(2, 10), confirm: true, b =>
        {
            Step(Instant(-4, 10, 30), "pay advance", () => PayAsync(b, Reception, full: false, PaymentMethod.Cash));
            Step(Instant(-2, 10), "pickup", () => PickupAsync(b, PaymentMethod.Cash));
        });

        // Picked up and overdue since yesterday.
        Scenario(slot: 4, customer: 1, created: Instant(-5, 12), pickup: Local(-4, 10), ret: Local(-1, 10), confirm: true, b =>
        {
            Step(Instant(-5, 13), "pay in full by card", () => PayAsync(b, Accountant, full: true, PaymentMethod.Card));
            Step(Instant(-4, 10), "pickup", () => PickupAsync(b, PaymentMethod.Card));
        });

        // Booked online by the demo renter, confirmed this morning, advance paid.
        Scenario(slot: 1, customer: 0, created: now.AddHours(-20), pickup: Local(3, 10), ret: Local(6, 10), confirm: false, byRenter: true, setup: b =>
        {
            Step(now.AddHours(-3), "confirm", () => ConfirmAsync(b));
            Step(now.AddHours(-2), "pay advance", () => PayAsync(b, Reception, full: false, PaymentMethod.Cash));
        });

        // Confirmed today, payment deadline still open.
        Scenario(slot: 5, customer: 2, created: now.AddHours(-2), pickup: Local(4, 10), ret: Local(7, 10), confirm: true, setup: _ => { });

        // Confirmed for the demo renter an hour ago: the advance is due online before the deadline (fake gateway, D34).
        Scenario(slot: 4, customer: 0, created: now.AddHours(-1), pickup: Local(6, 10), ret: Local(8, 10), confirm: true, setup: _ => { });

        // Confirmed and paid, pickup tomorrow.
        Scenario(slot: 7, customer: 3, created: Instant(-3, 15), pickup: Local(1, 10), ret: Local(3, 10), confirm: true, b =>
            Step(Instant(-3, 16), "pay in full by card", () => PayAsync(b, Accountant, full: true, PaymentMethod.Card)));

        // Pending: entered by reception, waiting for confirmation.
        Scenario(slot: 6, customer: 4, created: now.AddHours(-1), pickup: Local(5, 10), ret: Local(8, 10), confirm: false, setup: _ => { });

        // Pending: the demo renter's own online request.
        Scenario(slot: 3, customer: 0, created: now.AddMinutes(-30), pickup: Local(9, 10), ret: Local(11, 10), confirm: false, byRenter: true, setup: _ => { });

        // Cancelled by the demo renter while still pending (free).
        Scenario(slot: 0, customer: 0, created: now.AddHours(-5), pickup: Local(12, 10), ret: Local(14, 10), confirm: false, byRenter: true, setup: b =>
            Step(now.AddHours(-4), "renter cancels", () => CancelAsync(b, null, null)));

        // Confirmed with an advance, then moved to a dearer car with the price recalculated (old invoice voided).
        const int dearerCar = 7;
        Scenario(slot: 6, customer: 5, created: Instant(-2, 11), pickup: Local(10, 10), ret: Local(12, 10), confirm: true, secondSlot: dearerCar, setup: b =>
        {
            Step(Instant(-2, 12), "pay advance", () => PayAsync(b, Reception, full: false, PaymentMethod.Cash));
            Step(now.AddHours(-6), "change car", () => ReassignAsync(b, dearerCar));
        });

        // Pending for a customer whose license data is still missing.
        Scenario(slot: 1, customer: 10, created: now.AddHours(-3), pickup: Local(8, 10), ret: Local(10, 10), confirm: false, setup: _ => { });

        // A planned service next week.
        if (_cars.Count > 2)
        {
            Step(now.AddHours(-1), "plan a service", () => AsAsync(Operations, async sp => Must(await sp.GetRequiredService<MaintenanceService>().SaveAsync(new MaintenanceEditDto
            {
                CarId = _cars[2],
                Type = MaintenanceType.Service,
                StartLocal = Local(8, 9),
                EndLocal = Local(8, 17),
                Cost = 1800m,
                Notes = "تغيير الزيت والفلاتر",
            }, acceptOverlap: false), "plan a service")));
        }
    }

    private async Task RunPlanAsync(CancellationToken cancellationToken)
    {
        foreach (var step in _steps.OrderBy(s => s.At).ThenBy(s => s.Order).ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (step.At > _time.RealUtcNow)
            {
                throw new InvalidOperationException($"Demo step '{step.Name}' is planned in the future.");
            }

            // Synchronous: the shifted time stays in this method's flow for the awaited step.
            _time.TravelTo(step.At);
            await step.Run();
        }
    }

    private void Scenario(int slot, int customer, DateTimeOffset created, DateTime pickup, DateTime ret, bool confirm, Action<DemoBooking> setup) =>
        Scenario(slot, customer, created, pickup, ret, confirm, driver: false, byRenter: false, setup: setup);

    private void Scenario(int slot, int customer, DateTimeOffset created, DateTime pickup, DateTime ret, bool confirm,
        bool driver = false, bool byRenter = false, int? secondSlot = null, Action<DemoBooking>? setup = null)
    {
        if (Math.Max(slot, secondSlot ?? slot) >= _cars.Count)
        {
            return;
        }

        var booking = new DemoBooking();
        Step(created, "create booking", async () =>
        {
            var request = new BookingRequestDto
            {
                CarId = _cars[slot],
                CustomerId = _customers[customer],
                PickupLocal = pickup,
                ReturnLocal = ret,
                WithDriver = driver,
                ConfirmNow = confirm,
            };
            booking.Id = await AsAsync(byRenter ? _renter : Reception, async sp =>
                Must(await sp.GetRequiredService<BookingService>().CreateAsync(request), "create booking").Id);
        });
        setup?.Invoke(booking);
    }

    private void Step(DateTimeOffset at, string name, Func<Task> run) => _steps.Add((at, _steps.Count, name, run));

    private Task ConfirmAsync(DemoBooking b) =>
        AsAsync(Reception, async sp => Must(await sp.GetRequiredService<BookingService>().ConfirmAsync(b.Id, await VersionAsync(b)), "confirm"));

    private Task PayAsync(DemoBooking b, DemoUser user, bool full, PaymentMethod method) =>
        AsAsync(user, async sp =>
        {
            var billing = sp.GetRequiredService<BillingService>();
            var money = Must(await billing.GetBookingBillingAsync(b.Id), "read billing").Money;
            var amount = full
                ? money.BalanceDue
                : Math.Min(money.BalanceDue, Math.Ceiling(money.Due * AdvancePercent / 100m / 10m) * 10m);
            Must(await billing.RecordPaymentAsync(b.Id, new PaymentRecordDto { Amount = amount, Method = method }, await VersionAsync(b)), "record payment");
        });

    private Task RefundAsync(DemoBooking b, PaymentMethod method) =>
        AsAsync(Accountant, async sp =>
        {
            var billing = sp.GetRequiredService<BillingService>();
            var money = Must(await billing.GetBookingBillingAsync(b.Id), "read billing").Money;
            Must(await billing.RecordRefundAsync(b.Id, new RefundRecordDto { Amount = money.RefundDue, Method = method }, await VersionAsync(b)), "record refund");
        });

    private Task PickupAsync(DemoBooking b, PaymentMethod depositMethod) =>
        AsAsync(Operations, async sp => Must(await sp.GetRequiredService<BookingService>().PickupAsync(b.Id, new HandoverPickupDto
        {
            Odometer = await MileageAsync(b),
            FuelLevel = FuelLevel.Full,
            DepositMethod = depositMethod,
        }, await VersionAsync(b)), "pickup"));

    private Task ReturnAsync(DemoBooking b, int km, List<ExtraChargeDto>? extras = null, string? damage = null, PaymentMethod refundMethod = PaymentMethod.Cash) =>
        AsAsync(Operations, async sp => Must(await sp.GetRequiredService<BookingService>().ReturnAsync(b.Id, new HandoverReturnDto
        {
            Odometer = await MileageAsync(b) + km,
            FuelLevel = extras?.Count > 1 ? FuelLevel.Quarter : FuelLevel.Full,
            DamageNotes = damage,
            NeedsRepair = damage is not null,
            ExtraCharges = extras ?? [],
            ApplyDepositToBalance = true,
            DepositRefundMethod = refundMethod,
        }, await VersionAsync(b)), "return"));

    private Task ExtendAsync(DemoBooking b, DateTime newReturnLocal) =>
        AsAsync(Operations, async sp => Must(await sp.GetRequiredService<BookingService>().ExtendAsync(b.Id, newReturnLocal, await VersionAsync(b)), "extend"));

    private Task ReassignAsync(DemoBooking b, int slot) =>
        AsAsync(Operations, async sp => Must(await sp.GetRequiredService<BookingService>().ReassignAsync(b.Id, _cars[slot], recalculatePrice: true, await VersionAsync(b)), "reassign"));

    private Task CancelAsync(DemoBooking b, DemoUser? staff, string? reason) =>
        AsAsync(staff ?? _renter, async sp => Must(await sp.GetRequiredService<BookingService>().CancelAsync(b.Id, reason, await VersionAsync(b)), "cancel"));

    private Task NoShowAsync(DemoBooking b) =>
        AsAsync(Reception, async sp => Must(await sp.GetRequiredService<BookingService>().MarkNoShowAsync(b.Id, "لم يحضر العميل ولم يرد على الاتصال", await VersionAsync(b)), "no-show"));

    private async Task ExpireAsync()
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<BookingService>().ExpireDueAsync();
    }

    private Task CorrectInvoiceAsync(DemoBooking b, string dropExtra, string reason) =>
        AsAsync(Accountant, async sp =>
        {
            var billing = sp.GetRequiredService<BillingService>();
            var current = Must(await billing.GetBookingBillingAsync(b.Id), "read billing").Invoices
                .Single(i => i.Type == InvoiceType.Rental && i.Status != InvoiceStatus.Void);
            var invoice = Must(await billing.GetInvoiceAsync(current.Id), "read invoice");
            var lines = invoice.Lines
                .Where(l => !(l.Kind == InvoiceLineKind.Extra && l.Description == dropExtra))
                .Select(l => new InvoiceLineEditDto { Kind = l.Kind, Description = l.Description, Quantity = l.Quantity, UnitPrice = l.UnitPrice, IsTaxable = l.IsTaxable })
                .ToList();
            Must(await billing.ReissueAsync(invoice.Id, new InvoiceReissueDto { Reason = reason, Lines = lines }, invoice.RowVersion), "reissue invoice");
        });

    private Task CloseRepairAsync(DemoBooking b) =>
        AsAsync(Operations, async sp =>
        {
            var (id, version) = await ReadAsync(async db =>
            {
                var carId = await db.Bookings.Where(x => x.Id == b.Id).Select(x => x.CarId).SingleAsync();
                var record = await db.MaintenanceRecords.Where(m => m.CarId == carId && m.EndDate == null).Select(m => new { m.Id, m.RowVersion }).SingleAsync();
                return (record.Id, record.RowVersion);
            });
            Must(await sp.GetRequiredService<MaintenanceService>().CloseAsync(id, version), "close repair");
        });

    // ---------- helpers ----------

    private DemoUser Admin => _staff[AppRoles.Admin];

    private DemoUser Operations => _staff[AppRoles.Operations];

    private DemoUser Accountant => _staff[AppRoles.Accountant];

    private DemoUser Reception => _staff[AppRoles.Reception];

    /// <summary>Company-local wall-clock time, <paramref name="day"/> days from today.</summary>
    private DateTime Local(int day, int hour, int minute = 0) =>
        _today.AddDays(day).ToDateTime(new TimeOnly(hour, minute));

    private DateTimeOffset Instant(int day, int hour, int minute = 0) => _clock.ToUtc(Local(day, hour, minute)).Value;

    private async Task AsAsync(DemoUser user, Func<IServiceProvider, Task> action)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IActingUser>().ActAs(user.Id, user.Roles);
        await action(scope.ServiceProvider);
    }

    private async Task<T> AsAsync<T>(DemoUser user, Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IActingUser>().ActAs(user.Id, user.Roles);
        return await action(scope.ServiceProvider);
    }

    private async Task<T> ReadAsync<T>(Func<AppDbContext, Task<T>> read)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await read(db);
    }

    private Task<byte[]> VersionAsync(DemoBooking b) =>
        ReadAsync(db => db.Bookings.Where(x => x.Id == b.Id).Select(x => x.RowVersion).SingleAsync());

    private Task<int> MileageAsync(DemoBooking b) =>
        ReadAsync(db => db.Bookings.Where(x => x.Id == b.Id).Select(x => x.Car!.Mileage).SingleAsync());

    private static T Must<T>(Result<T> result, string step) =>
        result.IsSuccess ? result.Value : throw Failed(step, result);

    private static void Must(Result result, string step)
    {
        if (result.IsFailure)
        {
            throw Failed(step, result);
        }
    }

    private static InvalidOperationException Failed(string step, Result result) =>
        new($"Demo seed failed at '{step}': {Codes(result)}");

    private static string Codes(Result result) => string.Join(", ", result.Errors.Select(e => e.Field is null ? e.Code : $"{e.Code} ({e.Field})"));

    private sealed record DemoUser(int Id, IReadOnlyCollection<string> Roles);

    private sealed class DemoBooking
    {
        public int Id { get; set; }
    }
}
