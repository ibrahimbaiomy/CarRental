using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Notifications;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CarRental.Web.Tests.Infrastructure;

/// <summary>
/// The real web app (Program) in memory over a throwaway SQL Server database created from the migrations,
/// with its own data folder and no real email. One instance per test class (xUnit class fixture).
/// </summary>
public class CarRentalWebFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string RenterPassword = "Passw0rdX!";

    private readonly string _connectionString = TestDatabase.CreateConnectionString("Web");
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), "CarRentalWebTests", Guid.NewGuid().ToString("N"));
    private AsyncServiceScope? _scope;

    public IClock Clock => Services.GetRequiredService<IClock>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Not Development: no user-secrets, no dev role users, no E2E database switch (D37).
        builder.UseEnvironment("Testing");
        // Component-library files (_content/BlazorKit/..., D65) are served from their projects as in Development;
        // a published app has them copied into wwwroot.
        builder.UseStaticWebAssets();
        builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
        builder.UseSetting("Storage:DataRoot", _dataRoot);
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");
        builder.UseSetting("Serilog:WriteTo:1:Args:path", Path.Combine(_dataRoot, "logs", "web-.log"));
        builder.UseSetting("Smtp:Host", "localhost");
        builder.UseSetting("Smtp:FromAddress", "noreply@test.local");
        builder.UseSetting("App:PublicBaseUrl", "https://localhost");
        builder.UseSetting("Seed:Admin:Email", "first.admin@test.local"); // required on a first start (D38)
        builder.UseSetting("Seed:Admin:Password", RenterPassword);
        AddSettings(builder);

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<INotificationSender>();
            services.AddSingleton<INotificationSender, NullEmailSender>();
        });
    }

    /// <summary>This instance's throwaway database.</summary>
    public string ConnectionString => _connectionString;

    /// <summary>This instance's data folder (uploads, logs), removed after the tests.</summary>
    protected string DataRoot => _dataRoot;

    /// <summary>Extra settings for derived factories (for example the demo seed).</summary>
    protected virtual void AddSettings(IWebHostBuilder builder)
    {
    }

    public HttpClient CreateBrowser() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = true,
    });

    public async Task<AppDbContext> DbAsync()
    {
        _scope ??= Services.CreateAsyncScope();
        return await _scope.Value.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
    }

    /// <summary>Company-local time on a day from today, e.g. LocalAt(3, 10) = in 3 days at 10:00.</summary>
    public DateTime LocalAt(int daysFromToday, int hour, int minute = 0) =>
        Clock.Today.AddDays(daysFromToday).ToDateTime(new TimeOnly(hour, minute));

    public DateTimeOffset Utc(DateTime local) => Clock.ToUtc(local).Value;

    public async Task<string> CategoryAsync()
    {
        await using var db = await DbAsync();
        var category = new CarCategory { NameAr = "فئة", NameEn = "Category", Slug = $"w-{Guid.NewGuid():N}"[..20], DepositAmount = 1000m };
        db.CarCategories.Add(category);
        await db.SaveChangesAsync();
        return category.Slug;
    }

    public async Task<int> CarAsync(string make, string model, decimal dailyPrice, CarColor? color = null, int year = 2024, string? categorySlug = null)
    {
        await using var db = await DbAsync();
        var category = categorySlug is null
            ? new CarCategory { NameAr = "فئة", NameEn = "Category", Slug = $"w-{Guid.NewGuid():N}"[..20], DepositAmount = 1000m }
            : await db.CarCategories.SingleAsync(c => c.Slug == categorySlug);
        var car = new Car
        {
            Make = make,
            Model = model,
            Year = year,
            Color = color,
            Mileage = 20_000,
            Category = category,
            DailyPrice = dailyPrice,
            IsActive = true,
            Status = CarStatus.Available,
            Slug = $"{FleetService.CarSlug(make, model, year)}-{Guid.NewGuid():N}",
        };
        car.SetPlate($"W {Guid.NewGuid():N}"[..18]);
        db.Cars.Add(car);
        await db.SaveChangesAsync();
        return car.Id;
    }

    /// <summary>A confirmed renter login (role Customer) with a linked customer record.</summary>
    public async Task<(string Email, int CustomerId)> RenterAsync()
    {
        var email = $"renter.{Guid.NewGuid():N}@test.local";
        await using var scope = Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, FullName = "Web Renter", EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, RenterPassword)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, AppRoles.Customer)).Succeeded);

        await using var db = await DbAsync();
        var customer = new Customer { FullName = "Web Renter", Phone = "0122" + user.Id.ToString("D7"), ApplicationUserId = user.Id };
        customer.SetEmail(email);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return (email, customer.Id);
    }

    /// <summary>A staff login with one role (D14), password <see cref="RenterPassword"/>.</summary>
    public async Task<string> StaffAsync(string role)
    {
        var email = $"staff.{Guid.NewGuid():N}@test.local";
        await using var scope = Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, FullName = "Web Staff", EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, RenterPassword)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return email;
    }

    /// <summary>A booking row straight in the database (another renter's), to make the car busy.</summary>
    public async Task BusyAsync(int carId, DateTime pickupLocal, DateTime returnLocal)
    {
        await using var db = await DbAsync();
        var customer = new Customer { FullName = "Other", Phone = "0100" + Random.Shared.Next(1_000_000, 9_999_999) };
        db.Customers.Add(customer);
        db.Bookings.Add(new CarRental.Core.Bookings.Booking
        {
            Number = $"T-{Guid.NewGuid():N}"[..20],
            CarId = carId,
            Customer = customer,
            PickupDate = Utc(pickupLocal),
            ReturnDate = Utc(returnLocal),
            Status = CarRental.Core.Bookings.BookingStatus.Confirmed,
            RentalDays = 1,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>A maintenance record straight in the database (open when <paramref name="endLocal"/> is null).</summary>
    public async Task MaintenanceAsync(int carId, DateTime startLocal, DateTime? endLocal)
    {
        await using var db = await DbAsync();
        db.MaintenanceRecords.Add(new CarRental.Core.Maintenance.MaintenanceRecord
        {
            CarId = carId,
            Type = CarRental.Core.Maintenance.MaintenanceType.Repair,
            StartDate = Utc(startLocal),
            EndDate = endLocal is DateTime end ? Utc(end) : null,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Outside Development and the demo the app does not migrate at startup (D38): run the migration step first, as a
    /// client deployment does. A factory that tests startup itself turns this off.
    /// </summary>
    protected virtual bool MigrateBeforeStart => true;

    public async Task InitializeAsync()
    {
        if (MigrateBeforeStart)
        {
            await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(_connectionString).Options);
            await db.Database.MigrateAsync();
        }

        // Starting the server runs the startup seeders.
        _ = Server;
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await using (var db = await DbAsync())
        {
            await db.Database.EnsureDeletedAsync();
        }

        if (_scope is not null)
        {
            await _scope.Value.DisposeAsync();
        }

        await DisposeAsync();
        try
        {
            Directory.Delete(_dataRoot, recursive: true);
        }
        catch (IOException)
        {
            // Log files may still be open; the temp folder is cleaned by the OS.
        }
    }

    private sealed class NullEmailSender : INotificationSender
    {
        public NotificationChannel Channel => NotificationChannel.Email;

        public Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
