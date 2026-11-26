using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Data.Seed;
using CarRental.Core.Fleet;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Bookings;

public sealed class BookingFixture : IAsyncLifetime
{
    public CoreServicesFixture Core { get; } = new();

    public BookingTestData Data { get; private set; } = default!;

    public async Task InitializeAsync()
    {
        await Core.InitializeAsync();
        await using (var scope = Core.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(isDevelopment: false);
            await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
        }

        Data = new BookingTestData(Core);
        await Data.UpdateSettingsAsync(s =>
        {
            s.TaxPercent = 14;
            s.DriverEnabled = true;
            s.DriverDailyFee = 200;
            s.TurnaroundMinutes = 60;
            s.GraceMinutes = 60;
            s.CancellationFeeMode = CancellationFeeMode.Percent;
            s.CancellationFeeValue = 10;
            s.FreeCancellationHours = 48;
            s.CancellationFeeTaxable = true;
        });
    }

    public Task DisposeAsync() => Core.DisposeAsync();
}

// Tests in this class share one database and the settings row: xUnit runs them one at a time.
public class BookingCreationTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public BookingCreationTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    [Fact]
    public async Task Staff_booking_saves_prices_deposit_policy_and_a_number()
    {
        var car = await _data.CarAsync(dailyPrice: 900m, deposit: 2500m);
        var customer = await _data.CustomerAsync();

        var created = await _data.Bookings().CreateAsync(Request(car, customer, _data.LocalAt(3, 10), _data.LocalAt(6, 10), withDriver: true));

        Assert.True(created.IsSuccess, string.Join(",", created.Errors.Select(e => e.Code)));
        Assert.Matches(@"^BK-\d{4}-\d{6}$", created.Value.Number);
        var b = await _data.LoadAsync(created.Value.Id);
        Assert.Equal(BookingStatus.Pending, b.Status);
        Assert.Equal(BookingSource.Staff, b.Source);
        Assert.Null(b.ExpiresAt);
        Assert.Equal(3, b.RentalDays);
        Assert.Equal(900m, b.DailyPrice);
        Assert.Equal(200m, b.DriverDailyFee);
        Assert.Equal(3300m, b.Subtotal); // 3 x (900 + 200)
        Assert.Equal(14m, b.TaxPercent);
        Assert.Equal(462m, b.TaxAmount);
        Assert.Equal(3762m, b.TotalAmount);
        Assert.Equal(2500m, b.DepositAmount);
        Assert.Equal(CancellationFeeMode.Percent, b.CancellationFeeMode);
        Assert.Equal(10m, b.CancellationFeeValue);
        Assert.Equal(48, b.FreeCancellationHours);
        Assert.True(b.CancellationFeeTaxable);
        Assert.Equal(TimeSpan.Zero, b.PickupDate.Offset);
        Assert.Equal(_data.Utc(_data.LocalAt(3, 10)), b.PickupDate);
    }

    [Fact]
    public async Task Renter_books_for_own_record_and_waits_for_payment_when_paying_before_confirmation()
    {
        var car = await _data.CarAsync();
        var (customerId, userId) = await _data.RenterAsync();
        await _data.UpdateSettingsAsync(s => s.OnlinePaymentTiming = OnlinePaymentTiming.BeforeConfirmation);
        try
        {
            _data.ActAsRenter(userId);
            var request = Request(car, customerId: 999_999, _data.LocalAt(4, 10), _data.LocalAt(5, 10)); // ignored for renters
            var created = await _data.Bookings().CreateAsync(request);

            Assert.True(created.IsSuccess, string.Join(",", created.Errors.Select(e => e.Code)));
            var b = await _data.LoadAsync(created.Value.Id);
            Assert.Equal(customerId, b.CustomerId);
            Assert.Equal(BookingSource.Website, b.Source);
            Assert.Equal(_core.Time.GetUtcNow().AddMinutes(30), b.ExpiresAt);
        }
        finally
        {
            await _data.UpdateSettingsAsync(s => s.OnlinePaymentTiming = OnlinePaymentTiming.None);
        }
    }

    [Fact]
    public async Task Renter_pending_limit_counts_unexpired_pending_only_and_staff_are_exempt()
    {
        var (customerId, userId) = await _data.RenterAsync();
        _data.ActAsRenter(userId);
        for (var i = 0; i < 2; i++)
        {
            var ok = await _data.Bookings().CreateAsync(Request(await _data.CarAsync(), 0, _data.LocalAt(4, 10), _data.LocalAt(5, 10)));
            Assert.True(ok.IsSuccess);
        }

        var third = await _data.Bookings().CreateAsync(Request(await _data.CarAsync(), 0, _data.LocalAt(4, 10), _data.LocalAt(5, 10)));
        Assert.Equal(BookingErrors.TooManyPending, third.Errors.Single().Code);

        _data.ActAsStaff();
        var byStaff = await _data.Bookings().CreateAsync(Request(await _data.CarAsync(), customerId, _data.LocalAt(4, 10), _data.LocalAt(5, 10)));
        Assert.True(byStaff.IsSuccess);

        // An expired pending request no longer counts.
        await using (var db = await _data.DbAsync())
        {
            var oldest = await db.Bookings.Where(b => b.CustomerId == customerId && b.Source == BookingSource.Website).OrderBy(b => b.Id).FirstAsync();
            oldest.ExpiresAt = _core.Time.GetUtcNow().AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        _data.ActAsRenter(userId);
        var afterExpiry = await _data.Bookings().CreateAsync(Request(await _data.CarAsync(), 0, _data.LocalAt(4, 10), _data.LocalAt(5, 10)));
        Assert.True(afterExpiry.IsSuccess, string.Join(",", afterExpiry.Errors.Select(e => e.Code)));
    }

    [Fact]
    public async Task Retired_out_of_service_and_missing_cars_and_disabled_driver_are_rejected()
    {
        var customer = await _data.CustomerAsync();

        Assert.Equal(BookingErrors.CarNotBookable, (await Create(await _data.CarAsync(isActive: false), customer)).Errors.Single().Code);
        Assert.Equal(BookingErrors.CarNotBookable, (await Create(await _data.CarAsync(status: CarStatus.OutOfService), customer)).Errors.Single().Code);
        Assert.Equal(BookingErrors.CarNotFound, (await Create(987_654, customer)).Errors.Single().Code);
        Assert.Equal(BookingErrors.CustomerNotFound, (await Create(await _data.CarAsync(), 987_654)).Errors.Single().Code);

        await _data.UpdateSettingsAsync(s => s.DriverEnabled = false);
        try
        {
            var withDriver = await _data.Bookings().CreateAsync(Request(await _data.CarAsync(), customer, _data.LocalAt(3, 10), _data.LocalAt(4, 10), withDriver: true));
            Assert.Equal(BookingErrors.DriverNotOffered, withDriver.Errors.Single().Code);
        }
        finally
        {
            await _data.UpdateSettingsAsync(s => s.DriverEnabled = true);
        }
    }

    [Fact]
    public async Task Overlapping_and_turnaround_requests_are_refused_and_a_free_slot_is_accepted()
    {
        var car = await _data.CarAsync();
        var customer = await _data.CustomerAsync();
        Assert.True((await Create(car, customer, _data.LocalAt(10, 10), _data.LocalAt(12, 10))).IsSuccess);

        Assert.Equal(BookingErrors.CarNotAvailable, (await Create(car, customer, _data.LocalAt(11, 10), _data.LocalAt(13, 10))).Errors.Single().Code);
        // Starts 30 minutes after the return: inside the 60-minute turnaround.
        Assert.Equal(BookingErrors.CarNotAvailable, (await Create(car, customer, _data.LocalAt(12, 10, 30), _data.LocalAt(13, 11))).Errors.Single().Code);
        // Starts exactly at return + turnaround: free.
        Assert.True((await Create(car, customer, _data.LocalAt(12, 11), _data.LocalAt(13, 11))).IsSuccess);
    }

    [Fact]
    public async Task Concurrent_requests_for_the_same_car_let_exactly_one_win()
    {
        var car = await _data.CarAsync();
        var customer = await _data.CustomerAsync();

        // Overlapping requests from parallel scopes, each in its own transaction (D31).
        var requests = Enumerable.Range(0, 6)
            .Select(i => Request(car, customer, _data.LocalAt(20, 10), _data.LocalAt(22 + i % 2, 10)))
            .ToList();
        var results = await Task.WhenAll(requests.Select(r => Task.Run(() => _data.Bookings().CreateAsync(r))));

        Assert.Single(results, r => r.IsSuccess);
        Assert.All(results.Where(r => r.IsFailure), r => Assert.Equal(BookingErrors.CarNotAvailable, r.Errors.Single().Code));
        await using var db = await _data.DbAsync();
        Assert.Equal(1, await db.Bookings.CountAsync(b => b.CarId == car));
    }

    [Fact]
    public async Task Customer_and_car_with_bookings_cannot_be_deleted_and_the_time_zone_is_locked()
    {
        var car = await _data.CarAsync();
        var customer = await _data.CustomerAsync();
        Assert.True((await Create(car, customer)).IsSuccess);

        _data.ActAsStaff(AppRoles.Operations);
        var customers = _core.CreateScope().ServiceProvider.GetRequiredService<CustomerService>();
        Assert.Equal(CustomerErrors.HasBookings, (await customers.DeleteAsync(customer)).Errors.Single().Code);

        var fleet = _core.CreateScope().ServiceProvider.GetRequiredService<FleetService>();
        Assert.Equal(FleetErrors.CarHasBookings, (await fleet.DeleteCarAsync(car)).Errors.Single().Code);

        _data.ActAsStaff(AppRoles.Admin);
        var settings = _core.CreateScope().ServiceProvider.GetRequiredService<SettingsService>();
        var form = (await settings.GetAsync()).Value;
        form.TimeZoneId = "Europe/Berlin";
        Assert.Equal(SettingsErrors.TimeZoneLockedByBookings, (await settings.SaveAsync(form)).Errors.Single().Code);
    }

    private Task<Result<BookingCreatedDto>> Create(int carId, int customerId, DateTime? pickup = null, DateTime? ret = null) =>
        _data.Bookings().CreateAsync(Request(carId, customerId, pickup ?? _data.LocalAt(3, 10), ret ?? _data.LocalAt(4, 10)));

    private static BookingRequestDto Request(int carId, int customerId, DateTime pickup, DateTime ret, bool withDriver = false) => new()
    {
        CarId = carId,
        CustomerId = customerId,
        PickupLocal = pickup,
        ReturnLocal = ret,
        WithDriver = withDriver,
    };
}

/// <summary>The D31 overlap query against rows inserted directly.</summary>
public class CarAvailabilityTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public CarAvailabilityTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    [Fact]
    public async Task Expired_pending_cancelled_and_completed_do_not_hold_the_car()
    {
        var car = await _data.CarAsync();
        var customer = await _data.CustomerAsync();
        var start = Now.AddDays(5);
        await _data.RawBookingAsync(car, customer, start, start.AddDays(1), BookingStatus.Pending, expiresAt: Now.AddMinutes(-1));
        await _data.RawBookingAsync(car, customer, start, start.AddDays(1), BookingStatus.Cancelled);
        await _data.RawBookingAsync(car, customer, start, start.AddDays(1), BookingStatus.Completed);
        await _data.RawBookingAsync(car, customer, start, start.AddDays(1), BookingStatus.Expired);

        Assert.False(await ConflictAsync(car, start, start.AddDays(1)));
    }

    [Fact]
    public async Task Unexpired_pending_and_confirmed_hold_the_car_and_a_confirmed_past_its_deadline_does_not()
    {
        var customer = await _data.CustomerAsync();
        var start = Now.AddDays(5);

        var pendingCar = await _data.CarAsync();
        await _data.RawBookingAsync(pendingCar, customer, start, start.AddDays(1), BookingStatus.Pending, expiresAt: Now.AddMinutes(10));
        Assert.True(await ConflictAsync(pendingCar, start, start.AddDays(1)));

        var confirmedCar = await _data.CarAsync();
        await _data.RawBookingAsync(confirmedCar, customer, start, start.AddDays(1), BookingStatus.Confirmed);
        Assert.True(await ConflictAsync(confirmedCar, start, start.AddDays(1)));

        var lapsedCar = await _data.CarAsync();
        await _data.RawBookingAsync(lapsedCar, customer, start, start.AddDays(1), BookingStatus.Confirmed, expiresAt: Now.AddMinutes(-1));
        Assert.False(await ConflictAsync(lapsedCar, start, start.AddDays(1)));
    }

    [Fact]
    public async Task Turnaround_applies_on_both_sides()
    {
        var car = await _data.CarAsync();
        var customer = await _data.CustomerAsync();
        var start = Now.AddDays(5);
        var end = start.AddDays(1);
        await _data.RawBookingAsync(car, customer, start, end, BookingStatus.Confirmed);

        Assert.True(await ConflictAsync(car, end.AddMinutes(59), end.AddDays(1)));   // after, inside the buffer
        Assert.False(await ConflictAsync(car, end.AddMinutes(60), end.AddDays(1)));  // after, at the buffer edge
        Assert.True(await ConflictAsync(car, start.AddDays(-1), start.AddMinutes(-59))); // before, inside the buffer
        Assert.False(await ConflictAsync(car, start.AddDays(-1), start.AddMinutes(-60)));
    }

    [Fact]
    public async Task Overdue_picked_up_booking_holds_the_car_until_now()
    {
        var car = await _data.CarAsync();
        var customer = await _data.CustomerAsync();
        await _data.RawBookingAsync(car, customer, Now.AddDays(-3), Now.AddHours(-5), BookingStatus.PickedUp);

        // Effective end is now: a booking starting within now + turnaround conflicts, later is free.
        Assert.True(await ConflictAsync(car, Now.AddMinutes(30), Now.AddDays(1)));
        Assert.False(await ConflictAsync(car, Now.AddMinutes(61), Now.AddDays(1)));
    }

    [Fact]
    public async Task Car_lock_blocks_a_second_transaction_until_the_first_ends()
    {
        var car = await _data.CarAsync();

        await using var first = await _data.DbAsync();
        await using var firstTx = await first.Database.BeginTransactionAsync();
        Assert.NotNull(await CarAvailability.LockCarAsync(first, car));

        await using var second = await _data.DbAsync();
        await using var secondTx = await second.Database.BeginTransactionAsync();
        await second.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 1500");

        // D31: the second lock must wait (here: time out), proving the hint really holds the row.
        var blocked = await Record.ExceptionAsync(() => CarAvailability.LockCarAsync(second, car));
        Assert.True(blocked is Microsoft.Data.SqlClient.SqlException { Number: 1222 }, blocked?.ToString());

        await firstTx.RollbackAsync();
        await secondTx.RollbackAsync();
        await using var third = await _data.DbAsync();
        await using var thirdTx = await third.Database.BeginTransactionAsync();
        Assert.NotNull(await CarAvailability.LockCarAsync(third, car)); // free again once the first ended
    }

    [Fact]
    public async Task The_booking_itself_can_be_excluded()
    {
        var car = await _data.CarAsync();
        var customer = await _data.CustomerAsync();
        var start = Now.AddDays(5);
        var id = await _data.RawBookingAsync(car, customer, start, start.AddDays(1), BookingStatus.Confirmed);

        Assert.False(await ConflictAsync(car, start, start.AddDays(2), excludeBookingId: id));
    }

    private async Task<bool> ConflictAsync(int carId, DateTimeOffset start, DateTimeOffset end, int excludeBookingId = 0)
    {
        await using var db = await _data.DbAsync();
        return await CarAvailability.HasConflictAsync(db, carId, start, end, turnaroundMinutes: 60, Now, excludeBookingId);
    }
}
