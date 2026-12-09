using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Bookings;

/// <summary>Seeds cars, customers and settings for booking tests, straight through the database.</summary>
public sealed class BookingTestData
{
    private static int _nationalIdCounter;
    private readonly CoreServicesFixture _core;

    public BookingTestData(CoreServicesFixture core)
    {
        _core = core;
    }

    public IClock Clock => _core.Services.GetRequiredService<IClock>();

    /// <summary>Company-local time on a day from today, e.g. LocalAt(3, 10) = in 3 days at 10:00.</summary>
    public DateTime LocalAt(int daysFromToday, int hour, int minute = 0) =>
        Clock.Today.AddDays(daysFromToday).ToDateTime(new TimeOnly(hour, minute));

    public DateTimeOffset Utc(DateTime local) => Clock.ToUtc(local).Value;

    public async Task UpdateSettingsAsync(Action<RentalSettings> change)
    {
        await using (var db = await _core.CreateDbContextAsync())
        {
            var s = await db.RentalSettings.SingleAsync();
            change(s);
            await db.SaveChangesAsync();
        }

        await _core.Services.GetRequiredService<CachedRuntimeSettings>().ReloadAsync();
    }

    public async Task<int> CarAsync(decimal dailyPrice = 1000m, decimal deposit = 2000m, bool isActive = true, CarStatus status = CarStatus.Available)
    {
        await using var db = await _core.CreateDbContextAsync();
        var category = new CarCategory { NameAr = "فئة", NameEn = "Category", Slug = $"cat-{Guid.NewGuid():N}", DepositAmount = deposit };
        var car = new Car { Make = "Toyota", Model = "Corolla", Year = 2024, Category = category, DailyPrice = dailyPrice, IsActive = isActive, Status = status, Slug = $"t-{Guid.NewGuid():N}" };
        car.SetPlate($"T {Guid.NewGuid():N}"[..18]);
        db.Cars.Add(car);
        await db.SaveChangesAsync();
        return car.Id;
    }

    public async Task<int> CustomerAsync(string name = "Walk In")
    {
        await using var db = await _core.CreateDbContextAsync();
        var customer = new Customer { FullName = name, Phone = "010" + Random.Shared.Next(10_000_000, 99_999_999) };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    /// <summary>A walk-in customer whose license data passes the confirm rules (D16).</summary>
    public async Task<int> LicensedCustomerAsync(string? email = null, Action<Customer>? change = null)
    {
        await using var db = await _core.CreateDbContextAsync();
        var customer = new Customer
        {
            FullName = "Licensed Renter",
            Phone = "012" + Random.Shared.Next(10_000_000, 99_999_999),
            NationalId = "29001011" + Interlocked.Increment(ref _nationalIdCounter).ToString("D6"),
            LicenseNumber = "L-" + Random.Shared.Next(100_000, 999_999),
            LicenseExpiry = Clock.Today.AddYears(3),
            DateOfBirth = new DateOnly(1990, 1, 1),
        };
        customer.SetEmail(email);
        change?.Invoke(customer);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    /// <summary>A renter with a login (role Customer) and a linked customer record; licensed: with licence data that passes D16.</summary>
    public async Task<(int CustomerId, int UserId)> RenterAsync(bool licensed = false)
    {
        var email = $"renter.{Guid.NewGuid():N}@test.local";
        await using var scope = _core.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, FullName = "Renter", EmailConfirmed = true };
        await users.CreateAsync(user, "Passw0rdX");
        await users.AddToRoleAsync(user, AppRoles.Customer);

        await using var db = await _core.CreateDbContextAsync();
        var customer = new Customer { FullName = "Renter", Phone = "0111" + user.Id, ApplicationUserId = user.Id };
        if (licensed)
        {
            customer.NationalId = "29001012" + Interlocked.Increment(ref _nationalIdCounter).ToString("D6");
            customer.LicenseNumber = "L-" + Random.Shared.Next(100_000, 999_999);
            customer.LicenseExpiry = Clock.Today.AddYears(3);
            customer.DateOfBirth = new DateOnly(1990, 1, 1);
        }

        customer.SetEmail(email);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return (customer.Id, user.Id);
    }

    /// <summary>Inserts a booking row directly (to set up overlap cases without the service rules).</summary>
    public async Task<int> RawBookingAsync(int carId, int customerId, DateTimeOffset pickup, DateTimeOffset ret,
        BookingStatus status, DateTimeOffset? expiresAt = null, Action<Booking>? change = null)
    {
        await using var db = await _core.CreateDbContextAsync();
        var settings = await db.RentalSettings.AsNoTracking().SingleAsync();
        var booking = new Booking
        {
            // Saved at creation like a real booking (D11, D25).
            GraceMinutes = settings.GraceMinutes,
            LateFeePerHour = settings.LateFeePerHour,
            Number = $"T-{Guid.NewGuid():N}"[..20],
            CarId = carId,
            CustomerId = customerId,
            PickupDate = pickup,
            ReturnDate = ret,
            Status = status,
            ExpiresAt = expiresAt,
            RentalDays = 1,
        };
        change?.Invoke(booking);
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking.Id;
    }

    public async Task SetOpsEmailsAsync(string? emails)
    {
        await using var db = await _core.CreateDbContextAsync();
        var row = await db.AppSettings.FirstOrDefaultAsync(a => a.Key == AppSettingKeys.OpsEmails);
        if (row is null)
        {
            db.AppSettings.Add(new AppSetting { Key = AppSettingKeys.OpsEmails, Value = emails });
        }
        else
        {
            row.Value = emails;
        }

        await db.SaveChangesAsync();
    }

    public void ActAsStaff(string role = AppRoles.Reception)
    {
        _core.CurrentUser.UserId = 5;
        _core.CurrentUser.SetRoles(role);
    }

    public void ActAsRenter(int userId)
    {
        _core.CurrentUser.UserId = userId;
        _core.CurrentUser.SetRoles(AppRoles.Customer);
    }

    public BookingService Bookings() => _core.CreateScope().ServiceProvider.GetRequiredService<BookingService>();

    public async Task<Booking> LoadAsync(int bookingId)
    {
        await using var db = await _core.CreateDbContextAsync();
        return await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == bookingId);
    }

    public Task<AppDbContext> DbAsync() => _core.CreateDbContextAsync();

    /// <summary>The RowVersion a screen would have loaded (empty for a missing booking).</summary>
    public async Task<byte[]> VersionAsync(int bookingId)
    {
        await using var db = await _core.CreateDbContextAsync();
        return await db.Bookings.Where(b => b.Id == bookingId).Select(b => b.RowVersion).SingleOrDefaultAsync() ?? [];
    }
}
