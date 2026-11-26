using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Bookings;

/// <summary>Extension (D28) and reassign (D43), including races through the D31 lock.</summary>
public class BookingChangeTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public BookingChangeTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    // ---------- extension ----------

    [Fact]
    public async Task Extension_reprices_with_the_saved_price_driver_fee_and_tax_and_emails_the_renter()
    {
        var car = await _data.CarAsync(dailyPrice: 1000m);
        var customer = await _data.LicensedCustomerAsync(email: Email());
        var id = await ConfirmedAsync(car, customer, _data.LocalAt(3, 10), _data.LocalAt(5, 10), withDriver: true);

        // Price and settings change after booking: the extension must not use them (D11, D28).
        await SetCarPriceAsync(car, 5000m);
        await _data.UpdateSettingsAsync(s => { s.TaxPercent = 20; s.DriverDailyFee = 999; });
        try
        {
            var result = await Extend(id, _data.LocalAt(7, 10));

            Assert.True(result.IsSuccess, Codes(result));
            var b = await _data.LoadAsync(id);
            Assert.Equal(_data.Utc(_data.LocalAt(7, 10)), b.ReturnDate);
            Assert.Equal(4, b.RentalDays);
            Assert.Equal(4800m, b.Subtotal); // 4 x (1000 + 200)
            Assert.Equal(672m, b.TaxAmount);  // saved 14%
            Assert.Equal(5472m, b.TotalAmount);
            Assert.True(await HasEmailAsync(id, NotificationTemplateKeys.BookingExtended));
        }
        finally
        {
            await _data.UpdateSettingsAsync(s => { s.TaxPercent = 14; s.DriverDailyFee = 200; });
        }
    }

    [Fact]
    public async Task Extension_only_moves_later_on_a_step_for_staff_from_confirmed_or_picked_up()
    {
        var car = await _data.CarAsync();
        var customer = await _data.LicensedCustomerAsync();
        var id = await ConfirmedAsync(car, customer, _data.LocalAt(3, 10), _data.LocalAt(5, 10));
        var bookings = _data.Bookings();

        Assert.Equal(BookingErrors.ExtendNotLater, (await Extend(id, _data.LocalAt(5, 10))).Errors.Single().Code);
        Assert.Equal(BookingErrors.ExtendNotLater, (await Extend(id, _data.LocalAt(4, 10))).Errors.Single().Code);
        Assert.Equal(BookingErrors.InvalidTimeStep, (await Extend(id, _data.LocalAt(6, 10, 15))).Errors.Single().Code);

        var pending = await _data.RawBookingAsync(await _data.CarAsync(), customer, _data.Utc(_data.LocalAt(3, 10)), _data.Utc(_data.LocalAt(4, 10)), BookingStatus.Pending);
        Assert.Equal(BookingErrors.InvalidTransition, (await Extend(pending, _data.LocalAt(6, 10))).Errors.Single().Code);
        Assert.Equal(CommonErrors.NotFound, (await Extend(987_654, _data.LocalAt(6, 10))).Errors.Single().Code);

        var (_, userId) = await _data.RenterAsync();
        _data.ActAsRenter(userId);
        Assert.Equal(CommonErrors.Forbidden, (await Extend(id, _data.LocalAt(6, 10))).Errors.Single().Code);
    }

    [Fact]
    public async Task Overdue_picked_up_booking_extends_into_the_future_only()
    {
        var car = await _data.CarAsync();
        var customer = await _data.LicensedCustomerAsync();
        var id = await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(-3, 10)), _data.Utc(_data.LocalAt(-1, 10)), BookingStatus.PickedUp,
            change: b => { b.DailyPrice = 500m; b.TaxPercent = 14m; });

        Assert.Equal(BookingErrors.ReturnInPast, (await Extend(id, _data.LocalAt(-1, 12))).Errors.Single().Code);

        Assert.True((await Extend(id, _data.LocalAt(2, 10))).IsSuccess);
        var b = await _data.LoadAsync(id);
        Assert.Equal(5, b.RentalDays);
        Assert.Equal((2500m, 350m, 2850m), (b.Subtotal, b.TaxAmount, b.TotalAmount));
    }

    [Fact]
    public async Task Extension_is_blocked_by_the_next_booking_and_its_turnaround()
    {
        var car = await _data.CarAsync();
        var customer = await _data.LicensedCustomerAsync();
        var id = await ConfirmedAsync(car, customer, _data.LocalAt(3, 10), _data.LocalAt(5, 10));
        await ConfirmedAsync(car, customer, _data.LocalAt(5, 12), _data.LocalAt(6, 12));

        // Next pickup 12:00 with a 60-minute turnaround: 11:30 conflicts, 11:00 fits exactly.
        Assert.Equal(BookingErrors.CarNotAvailable, (await Extend(id, _data.LocalAt(5, 11, 30))).Errors.Single().Code);
        Assert.True((await Extend(id, _data.LocalAt(5, 11))).IsSuccess);
        Assert.Equal(BookingErrors.CarNotAvailable, (await Extend(id, _data.LocalAt(7, 10))).Errors.Single().Code);
    }

    [Fact]
    public async Task Extension_and_a_new_booking_for_the_extended_days_let_exactly_one_win()
    {
        for (var round = 0; round < 5; round++)
        {
            var car = await _data.CarAsync();
            var customer = await _data.LicensedCustomerAsync();
            var id = await ConfirmedAsync(car, customer, _data.LocalAt(3, 10), _data.LocalAt(5, 10));

            var extend = Task.Run(() => Extend(id, _data.LocalAt(8, 10)));
            var create = Task.Run(async () => (Result)await _data.Bookings().CreateAsync(Request(car, customer, _data.LocalAt(6, 10), _data.LocalAt(7, 10))));
            var results = await Task.WhenAll(extend, create);

            Assert.Single(results, r => r.IsSuccess);
            Assert.Equal(BookingErrors.CarNotAvailable, results.Single(r => r.IsFailure).Errors.Single().Code);
        }
    }

    [Fact]
    public async Task Stale_version_is_refused_without_changes()
    {
        var car = await _data.CarAsync();
        var id = await ConfirmedAsync(car, await _data.LicensedCustomerAsync(), _data.LocalAt(3, 10), _data.LocalAt(5, 10));
        var seen = await VersionAsync(id);
        Assert.True((await Extend(id, _data.LocalAt(6, 10))).IsSuccess); // someone else changed it

        Assert.Equal(CommonErrors.ConcurrencyConflict, (await _data.Bookings().ExtendAsync(id, _data.LocalAt(7, 10), seen)).Errors.Single().Code);
        Assert.Equal(CommonErrors.ConcurrencyConflict, (await _data.Bookings().ReassignAsync(id, await _data.CarAsync(), false, seen)).Errors.Single().Code);
        var b = await _data.LoadAsync(id);
        Assert.Equal((car, _data.Utc(_data.LocalAt(6, 10))), (b.CarId, b.ReturnDate));
    }

    [Fact]
    public async Task Reassign_and_extend_of_the_same_booking_at_once_let_exactly_one_win_and_keep_data_consistent()
    {
        for (var round = 0; round < 8; round++)
        {
            var from = await _data.CarAsync(dailyPrice: 1000m);
            var to = await _data.CarAsync(dailyPrice: 1000m);
            var id = await ConfirmedAsync(from, await _data.LicensedCustomerAsync(), _data.LocalAt(3, 10), _data.LocalAt(5, 10));
            var before = await _data.LoadAsync(id);
            var seen = before.RowVersion; // both staff members opened the same booking

            var results = await Task.WhenAll(
                Task.Run(() => _data.Bookings().ReassignAsync(id, to, false, seen)),
                Task.Run(() => _data.Bookings().ExtendAsync(id, _data.LocalAt(7, 10), seen)));

            Assert.Single(results, r => r.IsSuccess);
            Assert.Equal(CommonErrors.ConcurrencyConflict, results.Single(r => r.IsFailure).Errors.Single().Code);

            // Exactly one change is stored, never a mix of both.
            var b = await _data.LoadAsync(id);
            if (results[0].IsSuccess)
            {
                Assert.Equal((to, before.ReturnDate, before.RentalDays, before.TotalAmount), (b.CarId, b.ReturnDate, b.RentalDays, b.TotalAmount));
                Assert.False(await HasEmailAsync(id, NotificationTemplateKeys.BookingExtended));
            }
            else
            {
                Assert.Equal((from, _data.Utc(_data.LocalAt(7, 10)), 4), (b.CarId, b.ReturnDate, b.RentalDays));
                Assert.Equal(4560m, b.TotalAmount); // 4 x 1000 + 14%
                Assert.False(await HasEmailAsync(id, NotificationTemplateKeys.BookingReassigned));
            }

            await using var db = await _data.DbAsync();
            Assert.Equal(1, await db.Bookings.CountAsync(x => x.CarId == from || x.CarId == to));
        }
    }

    // ---------- reassign ----------

    [Fact]
    public async Task Reassign_keeps_the_saved_price_by_default_and_emails_the_renter()
    {
        var from = await _data.CarAsync(dailyPrice: 1000m, deposit: 2000m);
        var to = await _data.CarAsync(dailyPrice: 1500m, deposit: 3000m);
        var id = await ConfirmedAsync(from, await _data.LicensedCustomerAsync(email: Email()), _data.LocalAt(3, 10), _data.LocalAt(5, 10));
        var before = await _data.LoadAsync(id);

        var result = await Reassign(id, to, recalculatePrice: false);

        Assert.True(result.IsSuccess, Codes(result));
        var b = await _data.LoadAsync(id);
        Assert.Equal(to, b.CarId);
        Assert.Equal((1000m, 2000m, before.Subtotal, before.TotalAmount), (b.DailyPrice, b.DepositAmount, b.Subtotal, b.TotalAmount));
        Assert.True(await HasEmailAsync(id, NotificationTemplateKeys.BookingReassigned));
    }

    [Fact]
    public async Task Reassign_with_recalculation_uses_the_new_car_price_and_deposit_and_keeps_the_rest()
    {
        var from = await _data.CarAsync(dailyPrice: 1000m, deposit: 2000m);
        var to = await _data.CarAsync(dailyPrice: 1500m, deposit: 3000m);
        var id = await ConfirmedAsync(from, await _data.LicensedCustomerAsync(), _data.LocalAt(3, 10), _data.LocalAt(5, 10), withDriver: true);

        await _data.UpdateSettingsAsync(s => { s.TaxPercent = 20; s.DriverDailyFee = 999; s.CancellationFeeValue = 50; });
        try
        {
            Assert.True((await Reassign(id, to, recalculatePrice: true)).IsSuccess);
        }
        finally
        {
            await _data.UpdateSettingsAsync(s => { s.TaxPercent = 14; s.DriverDailyFee = 200; s.CancellationFeeValue = 10; });
        }

        var b = await _data.LoadAsync(id);
        Assert.Equal((1500m, 3000m, 200m, 14m), (b.DailyPrice, b.DepositAmount, b.DriverDailyFee, b.TaxPercent));
        Assert.Equal(2, b.RentalDays);
        Assert.Equal((3400m, 476m, 3876m), (b.Subtotal, b.TaxAmount, b.TotalAmount)); // 2 x (1500 + 200), 14%
        Assert.Equal((CancellationFeeMode.Percent, 10m, 48, true),
            (b.CancellationFeeMode, b.CancellationFeeValue, b.FreeCancellationHours, b.CancellationFeeTaxable));
    }

    [Fact]
    public async Task Reassign_refuses_same_missing_unbookable_or_busy_cars_and_wrong_states()
    {
        var customer = await _data.LicensedCustomerAsync();
        var from = await _data.CarAsync();
        var id = await ConfirmedAsync(from, customer, _data.LocalAt(3, 10), _data.LocalAt(5, 10));
        var busy = await _data.CarAsync();
        await ConfirmedAsync(busy, customer, _data.LocalAt(4, 10), _data.LocalAt(6, 10));
        var bookings = _data.Bookings();

        Assert.Equal(BookingErrors.SameCar, (await Reassign(id, from, false)).Errors.Single().Code);
        Assert.Equal(BookingErrors.CarNotFound, (await Reassign(id, 987_654, false)).Errors.Single().Code);
        Assert.Equal(BookingErrors.CarNotBookable, (await Reassign(id, await _data.CarAsync(status: CarStatus.OutOfService), false)).Errors.Single().Code);
        Assert.Equal(BookingErrors.CarNotBookable, (await Reassign(id, await _data.CarAsync(isActive: false), false)).Errors.Single().Code);
        Assert.Equal(BookingErrors.CarNotAvailable, (await Reassign(id, busy, false)).Errors.Single().Code);
        Assert.Equal(from, (await _data.LoadAsync(id)).CarId);

        var pickedUp = await _data.RawBookingAsync(await _data.CarAsync(), customer, _data.Utc(_data.LocalAt(-1, 10)), _data.Utc(_data.LocalAt(1, 10)), BookingStatus.PickedUp);
        Assert.Equal(BookingErrors.InvalidTransition, (await Reassign(pickedUp, await _data.CarAsync(), false)).Errors.Single().Code);

        var (_, userId) = await _data.RenterAsync();
        _data.ActAsRenter(userId);
        Assert.Equal(CommonErrors.Forbidden, (await Reassign(id, await _data.CarAsync(), false)).Errors.Single().Code);
    }

    [Fact]
    public async Task Two_reassigns_and_a_new_booking_racing_for_one_car_let_exactly_one_win()
    {
        for (var round = 0; round < 5; round++)
        {
            var customer = await _data.LicensedCustomerAsync();
            var target = await _data.CarAsync();
            var first = await ConfirmedAsync(await _data.CarAsync(), customer, _data.LocalAt(3, 10), _data.LocalAt(5, 10));
            var second = await ConfirmedAsync(await _data.CarAsync(), customer, _data.LocalAt(4, 10), _data.LocalAt(6, 10));

            var results = await Task.WhenAll(
                Task.Run(() => Reassign(first, target, false)),
                Task.Run(() => Reassign(second, target, false)),
                Task.Run(async () => (Result)await _data.Bookings().CreateAsync(Request(target, customer, _data.LocalAt(4, 12), _data.LocalAt(5, 12)))));

            Assert.Single(results, r => r.IsSuccess);
            Assert.All(results.Where(r => r.IsFailure), r => Assert.Equal(BookingErrors.CarNotAvailable, r.Errors.Single().Code));
            await using var db = await _data.DbAsync();
            Assert.Equal(1, await db.Bookings.CountAsync(b => b.CarId == target));
        }
    }

    // ---------- helpers ----------

    /// <summary>Extend as a staff screen would: with the version it loaded.</summary>
    private async Task<Result> Extend(int bookingId, DateTime newReturnLocal) =>
        await _data.Bookings().ExtendAsync(bookingId, newReturnLocal, await VersionAsync(bookingId));

    private async Task<Result> Reassign(int bookingId, int newCarId, bool recalculatePrice) =>
        await _data.Bookings().ReassignAsync(bookingId, newCarId, recalculatePrice, await VersionAsync(bookingId));

    private async Task<byte[]> VersionAsync(int bookingId)
    {
        await using var db = await _data.DbAsync();
        return await db.Bookings.Where(b => b.Id == bookingId).Select(b => b.RowVersion).SingleOrDefaultAsync() ?? [];
    }

    private async Task<int> ConfirmedAsync(int carId, int customerId, DateTime pickup, DateTime ret, bool withDriver = false)
    {
        var request = Request(carId, customerId, pickup, ret);
        request.WithDriver = withDriver;
        request.ConfirmNow = true;
        var created = await _data.Bookings().CreateAsync(request);
        Assert.True(created.IsSuccess, Codes(created));
        return created.Value.Id;
    }

    private async Task SetCarPriceAsync(int carId, decimal price)
    {
        await using var db = await _data.DbAsync();
        (await db.Cars.SingleAsync(c => c.Id == carId)).DailyPrice = price;
        await db.SaveChangesAsync();
    }

    private async Task<bool> HasEmailAsync(int bookingId, string templateKey)
    {
        await using var db = await _data.DbAsync();
        return await db.Notifications.AnyAsync(n =>
            n.RelatedEntityType == nameof(Booking) && n.RelatedEntityId == bookingId && n.TemplateKey == templateKey);
    }

    private static string Email() => $"c.{Guid.NewGuid():N}@test.local";

    private static string Codes(Result result) => string.Join(",", result.Errors.Select(e => e.Code));

    private static BookingRequestDto Request(int carId, int customerId, DateTime pickup, DateTime ret) => new()
    {
        CarId = carId,
        CustomerId = customerId,
        PickupLocal = pickup,
        ReturnLocal = ret,
    };
}
