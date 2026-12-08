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

/// <summary>D68: Arabic-aware search on every staff list: the stored key and the query follow the same rules.</summary>
public class ArabicSearchTests : IClassFixture<BookingFixture>
{
    private readonly BookingFixture _fixture;
    private readonly BookingTestData _data;

    public ArabicSearchTests(BookingFixture fixture)
    {
        _fixture = fixture;
        _data = fixture.Data;
        _data.ActAsStaff(AppRoles.Admin);
    }

    [Theory]
    [InlineData("أسامة", "اسامه")]
    [InlineData("إيمان", "ايمان")]
    [InlineData("آمال", "امال")]
    [InlineData("مصطفى", "مصطفي")]
    [InlineData("مُحَمَّد", "محمد")]
    [InlineData("محـــمد", "محمد")]
    [InlineData("  Toyota COROLLA ", "toyota corolla")]
    [InlineData(null, "")]
    [InlineData("   ", "")]
    public void Normalize_follows_the_rules(string? text, string expected) =>
        Assert.Equal(expected, ArabicSearch.Normalize(text));

    [Theory]
    [InlineData("أسامة الشافعى")]
    [InlineData("مُحَمَّد  عبدالـــله")]
    [InlineData(" آمال إيمان ")]
    [InlineData("Toyota COROLLA")]
    public async Task The_migration_backfill_gives_the_same_key(string text)
    {
        await using var db = await _data.DbAsync();
        var sql = $"SELECT {ArabicSearch.SqlExpression("CAST(@p0 AS nvarchar(200))")} AS Value";
        var fromSql = await db.Database.SqlQueryRaw<string>(sql, new Microsoft.Data.SqlClient.SqlParameter("@p0", text)).SingleAsync();
        Assert.Equal(ArabicSearch.Normalize(text), fromSql);
    }

    [Fact]
    public void The_stored_key_follows_the_text()
    {
        var car = new Car { Make = "تويوتا", Model = "كورولا" };
        car.Model = "يارِس";
        Assert.Equal("تويوتا يارس", car.SearchText);
        Assert.Equal("اسامه", new Customer { FullName = "أسامة" }.SearchName);
        Assert.Equal("", new Incident { Location = null }.SearchLocation);
    }

    [Fact]
    public async Task Customers_bookings_and_invoices_find_the_name_written_differently()
    {
        var customer = await _data.LicensedCustomerAsync(change: c => c.FullName = "أسامة الشافعى");
        var car = await _data.CarAsync(1000m);
        var created = await _data.Bookings().CreateAsync(new BookingRequestDto
        {
            CarId = car,
            CustomerId = customer,
            PickupLocal = _data.LocalAt(3, 10),
            ReturnLocal = _data.LocalAt(4, 10),
            ConfirmNow = true, // issues the invoice (D39)
        });
        Assert.True(created.IsSuccess, string.Join(", ", created.Errors.Select(e => e.Code)));

        await using var scope = _fixture.Core.CreateScope();
        var customers = await scope.ServiceProvider.GetRequiredService<CustomerService>().ListAsync(new CustomerFilterDto { Search = "اسامه الشافعي" });
        var bookings = await _data.Bookings().ListAsync(new BookingFilterDto { Search = "اسامه" });
        var invoices = await scope.ServiceProvider.GetRequiredService<BillingService>().ListInvoicesAsync(new InvoiceFilterDto { Search = "الشافعي" });

        Assert.Contains(customers.Value.Items, c => c.Id == customer);
        Assert.Contains(bookings.Value.Items, b => b.Id == created.Value.Id);
        Assert.Single(invoices.Value.Items);
    }

    [Fact]
    public async Task Customer_list_says_when_the_login_account_is_inactive()
    {
        var (customer, userId) = await _data.RenterAsync(licensed: true);
        await using (var db = await _data.DbAsync())
        {
            var user = await db.Users.SingleAsync(u => u.Id == userId);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        var phone = (await (await _data.DbAsync()).Customers.SingleAsync(c => c.Id == customer)).Phone;
        await using var scope = _fixture.Core.CreateScope();
        var row = (await scope.ServiceProvider.GetRequiredService<CustomerService>().ListAsync(new CustomerFilterDto { Search = phone })).Value.Items.Single();

        Assert.True(row.AccountInactive);
        Assert.True(row.HasAccount);
    }

    [Fact]
    public async Task Cars_maintenance_and_incidents_find_the_make_and_place_written_differently()
    {
        var car = await _data.CarAsync(1000m);
        await using (var db = await _data.DbAsync())
        {
            var entity = await db.Cars.SingleAsync(c => c.Id == car);
            entity.Make = "هيونداى";
            entity.Model = "إلنترا";
            db.MaintenanceRecords.Add(new MaintenanceRecord { CarId = car, Type = MaintenanceType.Service, StartDate = _data.Utc(_data.LocalAt(30, 10)) });
            db.Incidents.Add(new Incident
            {
                Number = "INC-TEST-" + car,
                CarId = car,
                OccurredAt = _data.Utc(_data.LocalAt(-1, 10)),
                Description = "Scratch",
                Location = "مدينة نصر",
            });
            await db.SaveChangesAsync();
        }

        await using var scope = _fixture.Core.CreateScope();
        var cars = await scope.ServiceProvider.GetRequiredService<FleetService>().ListCarsAsync(new CarFilterDto { Search = "هيونداي النترا" });
        var maintenance = await scope.ServiceProvider.GetRequiredService<MaintenanceService>().ListAsync(new MaintenanceFilterDto { Search = "هيونداي" });
        var incidents = await scope.ServiceProvider.GetRequiredService<IncidentService>().ListAsync(new IncidentFilterDto { Search = "مدينه نصر" });

        Assert.Contains(cars.Value.Items, c => c.Id == car);
        Assert.Single(maintenance.Value.Items);
        Assert.Single(incidents.Value.Items);
    }

    [Fact]
    public async Task Staff_users_and_notifications_find_the_text_written_differently()
    {
        await using (var db = await _data.DbAsync())
        {
            db.Notifications.Add(new Notification
            {
                Channel = NotificationChannel.Email,
                Recipient = "r@test.local",
                Subject = "تم تأكيد حجزك",
                Body = "x",
                TemplateKey = NotificationTemplateKeys.BookingConfirmed,
                Language = "ar",
            });
            await db.SaveChangesAsync();
        }

        await using var scope = _fixture.Core.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManagementService>();
        var staff = await users.CreateStaffAsync(new StaffCreateDto { FullName = "هالة إبراهيم", Email = "hala@test.local", Role = AppRoles.Operations }, "ar");
        Assert.True(staff.IsSuccess, string.Join(", ", staff.Errors.Select(e => e.Code)));

        var found = await users.ListStaffAsync(new StaffFilterDto { Search = "هاله ابراهيم" });
        var notifications = await scope.ServiceProvider.GetRequiredService<NotificationAdminService>()
            .ListAsync(new NotificationFilterDto { Search = "تاكيد حجزك" });

        Assert.Contains(found.Value.Items, u => u.Id == staff.Value);
        Assert.Single(notifications.Value.Items);
    }
}
