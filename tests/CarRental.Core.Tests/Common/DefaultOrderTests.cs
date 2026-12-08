using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Fleet;
using CarRental.Core.Incidents;
using CarRental.Core.Maintenance;
using CarRental.Core.Notifications;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Common;

/// <summary>
/// The default order of every list (UI guidelines §5, D69): newest created first when no sort is chosen. In each
/// test the first record gets a later CreatedAt than the second, so the list must follow CreatedAt, not the id.
/// Exceptions, not tested here: reports (fixed order, as the CSV), dashboard lists (by urgency) and the public /cars
/// (the renter's "Sort by", cheapest first by default: CarSearchSortTests).
/// </summary>
public class DefaultOrderTests : IClassFixture<BookingFixture>
{
    private readonly BookingFixture _fixture;
    private readonly BookingTestData _data;

    public DefaultOrderTests(BookingFixture fixture)
    {
        _fixture = fixture;
        _data = fixture.Data;
        _data.ActAsStaff(AppRoles.Admin);
    }

    private static string Tag() => "Order" + Guid.NewGuid().ToString("N")[..8];

    private T Service<T>() where T : notnull => _fixture.Core.CreateScope().ServiceProvider.GetRequiredService<T>();

    /// <summary>Makes <paramref name="id"/> look created a day later than it was.</summary>
    private async Task MakeNewerAsync<TEntity, TId>(TId id)
        where TEntity : BaseEntity<TId>
        where TId : struct
    {
        await using var db = await _data.DbAsync();
        await db.Set<TEntity>().IgnoreQueryFilters().Where(e => e.Id.Equals(id))
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.CreatedAt, e => e.CreatedAt.AddDays(1)));
    }

    [Fact]
    public async Task Customers()
    {
        var tag = Tag();
        var first = await _data.CustomerAsync($"{tag} A");
        var second = await _data.CustomerAsync($"{tag} B");
        await MakeNewerAsync<Customer, int>(first);

        var list = await Service<CustomerService>().ListAsync(new CustomerFilterDto { Search = tag });
        Assert.Equal([first, second], list.Value.Items.Select(c => c.Id));
    }

    [Fact]
    public async Task Cars_staff_and_public_newest_choice()
    {
        var tag = Tag();
        var first = await _data.CarAsync();
        var second = await _data.CarAsync();
        await using (var db = await _data.DbAsync())
        {
            foreach (var car in await db.Cars.Where(c => c.Id == first || c.Id == second).ToListAsync())
            {
                car.Make = tag;
            }

            await db.SaveChangesAsync();
        }

        await MakeNewerAsync<Car, int>(first);

        var staff = await Service<FleetService>().ListCarsAsync(new CarFilterDto { Search = tag });
        Assert.Equal([first, second], staff.Value.Items.Select(c => c.Id));
        // /cars is customer-facing (D1): cheapest first by default, "Newest" when the renter chooses it.
        var visitors = await _data.Bookings().SearchAsync(new CarSearchDto { Makes = [tag], Sort = CarSearchSort.Newest });
        Assert.Equal([first, second], visitors.Value.Items.Select(o => o.Car.Id));
    }

    [Fact]
    public async Task Categories()
    {
        var tag = Tag();
        int first, second;
        await using (var db = await _data.DbAsync())
        {
            var a = new CarCategory { NameAr = tag + "أ", NameEn = tag + " A", Slug = tag.ToLowerInvariant() + "-a" };
            db.CarCategories.Add(a);
            await db.SaveChangesAsync();
            var b = new CarCategory { NameAr = tag + "ب", NameEn = tag + " B", Slug = tag.ToLowerInvariant() + "-b" };
            db.CarCategories.Add(b);
            await db.SaveChangesAsync();
            (first, second) = (a.Id, b.Id);
        }

        await MakeNewerAsync<CarCategory, int>(first);

        var ids = (await Service<FleetService>().ListCategoriesAsync()).Value.Select(c => c.Id).Where(id => id == first || id == second);
        Assert.Equal([first, second], ids);
    }

    [Fact]
    public async Task Bookings_staff_and_the_renters_own()
    {
        var (customer, userId) = await _data.RenterAsync(licensed: true);
        var car = await _data.CarAsync();
        var first = await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(60, 10)), _data.Utc(_data.LocalAt(61, 10)), BookingStatus.Confirmed);
        var second = await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(70, 10)), _data.Utc(_data.LocalAt(71, 10)), BookingStatus.Confirmed);
        await MakeNewerAsync<Booking, int>(first);

        var phone = (await (await _data.DbAsync()).Customers.SingleAsync(c => c.Id == customer)).Phone;
        var staff = await _data.Bookings().ListAsync(new BookingFilterDto { Search = phone });
        Assert.Equal([first, second], staff.Value.Items.Select(b => b.Id));

        _data.ActAsRenter(userId);
        try
        {
            var mine = await _data.Bookings().MyBookingsAsync();
            Assert.Equal([first, second], mine.Value.Items.Select(b => b.Id));
        }
        finally
        {
            _data.ActAsStaff(AppRoles.Admin);
        }
    }

    [Fact]
    public async Task Invoices()
    {
        var tag = Tag();
        var customer = await _data.LicensedCustomerAsync(change: c => c.FullName = tag);
        var car = await _data.CarAsync();
        foreach (var day in new[] { 80, 90 })
        {
            var created = await _data.Bookings().CreateAsync(new BookingRequestDto
            {
                CarId = car,
                CustomerId = customer,
                PickupLocal = _data.LocalAt(day, 10),
                ReturnLocal = _data.LocalAt(day + 1, 10),
                ConfirmNow = true, // issues the invoice (D39)
            });
            Assert.True(created.IsSuccess, string.Join(", ", created.Errors.Select(e => e.Code)));
        }

        int[] ids;
        await using (var db = await _data.DbAsync())
        {
            ids = await db.Invoices.Where(i => i.CustomerName == tag).OrderBy(i => i.Id).Select(i => i.Id).ToArrayAsync();
        }

        await MakeNewerAsync<Invoice, int>(ids[0]);
        var list = await Service<BillingService>().ListInvoicesAsync(new InvoiceFilterDto { Search = tag });
        Assert.Equal([ids[0], ids[1]], list.Value.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task Maintenance_and_incidents()
    {
        var tag = Tag();
        var car = await _data.CarAsync();
        int m1, m2, i1, i2;
        await using (var db = await _data.DbAsync())
        {
            var first = new MaintenanceRecord { CarId = car, Type = MaintenanceType.Service, StartDate = _data.Utc(_data.LocalAt(100, 10)) };
            var firstIncident = new Incident { Number = tag + "-1", CarId = car, OccurredAt = _data.Utc(_data.LocalAt(-2, 10)), Description = "x" };
            db.AddRange(first, firstIncident);
            await db.SaveChangesAsync();
            var second = new MaintenanceRecord { CarId = car, Type = MaintenanceType.Repair, StartDate = _data.Utc(_data.LocalAt(110, 10)) };
            var secondIncident = new Incident { Number = tag + "-2", CarId = car, OccurredAt = _data.Utc(_data.LocalAt(-1, 10)), Description = "y" };
            db.AddRange(second, secondIncident);
            await db.SaveChangesAsync();
            (m1, m2, i1, i2) = (first.Id, second.Id, firstIncident.Id, secondIncident.Id);
        }

        await MakeNewerAsync<MaintenanceRecord, int>(m1);
        await MakeNewerAsync<Incident, int>(i1);

        var plate = (await (await _data.DbAsync()).Cars.SingleAsync(c => c.Id == car)).PlateNumber;
        var maintenance = await Service<MaintenanceService>().ListAsync(new MaintenanceFilterDto { Search = plate });
        Assert.Equal([m1, m2], maintenance.Value.Items.Select(m => m.Id));
        var incidents = await Service<IncidentService>().ListAsync(new IncidentFilterDto { Search = tag });
        Assert.Equal([i1, i2], incidents.Value.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task Email_log()
    {
        var tag = Tag();
        long first, second;
        await using (var db = await _data.DbAsync())
        {
            Notification Row(string n) => new()
            {
                Channel = NotificationChannel.Email,
                Recipient = "r@test.local",
                Subject = $"{tag} {n}",
                Body = "x",
                TemplateKey = NotificationTemplateKeys.BookingConfirmed,
                Language = "en",
            };
            var a = Row("A");
            db.Notifications.Add(a);
            await db.SaveChangesAsync();
            var b = Row("B");
            db.Notifications.Add(b);
            await db.SaveChangesAsync();
            (first, second) = (a.Id, b.Id);
        }

        await MakeNewerAsync<Notification, long>(first);
        var list = await Service<NotificationAdminService>().ListAsync(new NotificationFilterDto { Search = tag });
        Assert.Equal([first, second], list.Value.Items.Select(n => n.Id));
    }

    [Fact]
    public async Task Staff_users_newest_account_first()
    {
        // Identity users have no CreatedAt; their id follows creation order.
        var tag = Tag();
        var users = Service<UserManagementService>();
        var first = await users.CreateStaffAsync(new StaffCreateDto { FullName = $"{tag} A", Email = $"{tag}a@test.local", Role = AppRoles.Reception }, "en");
        var second = await users.CreateStaffAsync(new StaffCreateDto { FullName = $"{tag} B", Email = $"{tag}b@test.local", Role = AppRoles.Reception }, "en");

        var list = await users.ListStaffAsync(new StaffFilterDto { Search = tag });
        Assert.Equal([second.Value, first.Value], list.Value.Items.Select(u => u.Id));
    }
}
