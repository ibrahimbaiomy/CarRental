using CarRental.Core.Attachments;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Handovers;
using CarRental.Core.Maintenance;
using CarRental.Core.Notifications;
using CarRental.Core.Tests.Attachments;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Handovers;

// One database and one fake clock for the class; tests run one at a time and compute dates from the clock.
public class HandoverTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public HandoverTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    [Fact]
    public async Task Late_return_is_billed_with_the_grace_and_fee_saved_at_creation()
    {
        await _data.UpdateSettingsAsync(s => s.LateFeePerHour = 50m);
        try
        {
            var car = await _data.CarAsync(dailyPrice: 1000m);
            var created = await _data.Bookings().CreateAsync(new BookingRequestDto
            {
                CarId = car,
                CustomerId = await _data.LicensedCustomerAsync(),
                PickupLocal = _data.LocalAt(1, 10),
                ReturnLocal = _data.LocalAt(2, 10),
                ConfirmNow = true,
            });
            var id = created.Value.Id;
            var saved = await _data.LoadAsync(id);
            Assert.Equal((60, 50m), (saved.GraceMinutes, saved.LateFeePerHour));

            // Later setting changes do not touch the booking (D11).
            await _data.UpdateSettingsAsync(s => { s.LateFeePerHour = 999m; s.GraceMinutes = 0; });
            _core.Time.Advance(_data.Utc(_data.LocalAt(1, 9)) - Now);
            Assert.True((await Pickup(id, 100)).IsSuccess);

            _core.Time.Advance(TimeSpan.FromDays(2));
            var actual = _data.Clock.ToLocal(saved.ReturnDate).DateTime.AddHours(3).AddMinutes(30);
            var preview = await _data.Bookings().PreviewReturnAsync(id, actual);
            Assert.Equal((4, 200m), (preview.Value.LateHours, preview.Value.LateFeeAmount));
            Assert.True((await Return(id, new HandoverReturnDto { Odometer = 300, ActualReturnLocal = actual })).IsSuccess);

            var b = await _data.LoadAsync(id);
            Assert.Equal(BookingStatus.Completed, b.Status);
            Assert.Equal((4, 200m), (b.LateHours, b.LateFeeAmount));
            Assert.Equal(_data.Utc(actual), (await HandoverAsync(id, HandoverType.Return)).HandledAt);
        }
        finally
        {
            await _data.UpdateSettingsAsync(s => { s.LateFeePerHour = 0m; s.GraceMinutes = 60; });
        }
    }

    [Fact]
    public async Task Pickup_records_the_handover_updates_mileage_and_clears_the_deadline()
    {
        var car = await CarWithMileageAsync(5000);
        var id = await ConfirmedNowAsync(car, await _data.LicensedCustomerAsync(), expiresAt: Now.AddHours(3));

        Assert.Equal(HandoverErrors.OdometerBelowCurrent, (await Pickup(id, 4999)).Errors.Single().Code);
        Assert.True((await _data.Bookings().PickupAsync(id,
            new HandoverPickupDto { Odometer = 5100, FuelLevel = FuelLevel.Half, DamageNotes = "  scratch on rear bumper " },
            await _data.VersionAsync(id))).IsSuccess);

        var b = await _data.LoadAsync(id);
        Assert.Equal(BookingStatus.PickedUp, b.Status);
        Assert.Null(b.ExpiresAt);
        var h = await HandoverAsync(id, HandoverType.Pickup);
        Assert.Equal((5100, FuelLevel.Half, "scratch on rear bumper", 5, Now), (h.Odometer, h.FuelLevel, h.DamageNotes, h.HandledByUserId, h.HandledAt));
        await using var db = await _data.DbAsync();
        Assert.Equal(5100, (await db.Cars.SingleAsync(c => c.Id == car)).Mileage);
    }

    [Fact]
    public async Task Pickup_is_refused_before_the_day_after_the_deadline_and_for_the_wrong_status_or_customer()
    {
        var customer = await _data.LicensedCustomerAsync();
        var future = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddDays(2), Now.AddDays(3), BookingStatus.Confirmed);
        Assert.Equal(HandoverErrors.PickupTooEarly, (await Pickup(future, 0)).Errors.Single().Code);

        var lapsed = await ConfirmedNowAsync(await _data.CarAsync(), customer, expiresAt: Now.AddMinutes(-1));
        Assert.Equal(HandoverErrors.BookingLapsed, (await Pickup(lapsed, 0)).Errors.Single().Code);

        var pending = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddHours(-1), Now.AddDays(1), BookingStatus.Pending);
        Assert.Equal(BookingErrors.InvalidTransition, (await Pickup(pending, 0)).Errors.Single().Code);

        var blacklisted = await _data.LicensedCustomerAsync(change: c => c.IsBlacklisted = true);
        var refused = await ConfirmedNowAsync(await _data.CarAsync(), blacklisted);
        Assert.Equal(BookingErrors.CustomerBlacklisted, (await Pickup(refused, 0)).Errors.Single().Code);
        Assert.Equal(BookingStatus.Confirmed, (await _data.LoadAsync(refused)).Status);
    }

    [Fact]
    public async Task Pickup_waits_for_the_previous_renter_and_for_maintenance()
    {
        var customer = await _data.LicensedCustomerAsync();
        var car = await _data.CarAsync();
        await _data.RawBookingAsync(car, await _data.CustomerAsync(), Now.AddDays(-2), Now.AddHours(-2), BookingStatus.PickedUp); // overdue
        var next = await ConfirmedNowAsync(car, customer);
        Assert.Equal(HandoverErrors.CarStillRented, (await Pickup(next, 0)).Errors.Single().Code);

        var workshop = await _data.CarAsync();
        var booked = await ConfirmedNowAsync(workshop, customer);
        await using (var db = await _data.DbAsync())
        {
            db.MaintenanceRecords.Add(new MaintenanceRecord { CarId = workshop, Type = MaintenanceType.Repair, StartDate = Now.AddHours(5) });
            await db.SaveChangesAsync();
        }

        Assert.Equal(HandoverErrors.CarInMaintenance, (await Pickup(booked, 0)).Errors.Single().Code);
    }

    [Fact]
    public async Task Early_pickup_on_the_day_needs_the_car_free_from_now_and_keeps_the_booked_dates()
    {
        _core.Time.Advance(_data.Utc(_data.LocalAt(1, 8)) - Now); // tomorrow 08:00 local
        var customer = await _data.LicensedCustomerAsync();

        var car = await _data.CarAsync();
        await _data.RawBookingAsync(car, await _data.CustomerAsync(), _data.Utc(_data.LocalAt(0, 7)), _data.Utc(_data.LocalAt(0, 12, 30)), BookingStatus.Confirmed);
        var later = await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(0, 14)), _data.Utc(_data.LocalAt(1, 14)), BookingStatus.Confirmed);
        Assert.Equal(BookingErrors.CarNotAvailable, (await Pickup(later, 0)).Errors.Single().Code);

        var free = await _data.CarAsync();
        var early = await _data.RawBookingAsync(free, customer, _data.Utc(_data.LocalAt(0, 14)), _data.Utc(_data.LocalAt(1, 14)), BookingStatus.Confirmed);
        Assert.True((await Pickup(early, 0)).IsSuccess);
        var b = await _data.LoadAsync(early);
        Assert.Equal((_data.Utc(_data.LocalAt(0, 14)), BookingStatus.PickedUp), (b.PickupDate, b.Status));
    }

    [Fact]
    public async Task Return_checks_time_odometer_and_damage_notes()
    {
        var car = await _data.CarAsync();
        var id = await ConfirmedNowAsync(car, await _data.LicensedCustomerAsync());
        Assert.True((await Pickup(id, 1000)).IsSuccess);
        var nowLocal = _data.Clock.ToLocal(Now).DateTime;

        Assert.Equal(HandoverErrors.ReturnInFuture, (await Return(id, new HandoverReturnDto { Odometer = 1200, ActualReturnLocal = nowLocal.AddMinutes(30) })).Errors.Single().Code);
        Assert.Equal(HandoverErrors.ReturnBeforePickup, (await Return(id, new HandoverReturnDto { Odometer = 1200, ActualReturnLocal = nowLocal.AddHours(-2) })).Errors.Single().Code);
        Assert.Equal(HandoverErrors.OdometerBelowPickup, (await Return(id, new HandoverReturnDto { Odometer = 999 })).Errors.Single().Code);
        Assert.Equal(HandoverErrors.DamageNotesRequired, (await Return(id, new HandoverReturnDto { Odometer = 1200, NeedsRepair = true })).Errors.Single().Code);
        Assert.Equal(BookingStatus.PickedUp, (await _data.LoadAsync(id)).Status);

        _core.Time.Advance(TimeSpan.FromHours(5));
        Assert.True((await Return(id, new HandoverReturnDto { Odometer = 1350, FuelLevel = FuelLevel.Quarter, DamageNotes = "small dent" })).IsSuccess);
        var b = await _data.LoadAsync(id);
        Assert.Equal((BookingStatus.Completed, 0, 0m), (b.Status, b.LateHours, b.LateFeeAmount)); // early return: booked days stand
        Assert.Null((await HandoverAsync(id, HandoverType.Return)).MaintenanceRecordId);
        await using var db = await _data.DbAsync();
        Assert.Equal(1350, (await db.Cars.SingleAsync(c => c.Id == car)).Mileage);
        Assert.False(await db.MaintenanceRecords.AnyAsync(m => m.CarId == car));
    }

    [Fact]
    public async Task Damage_that_needs_repair_opens_maintenance_and_emails_the_bookings_it_hits()
    {
        await _data.SetOpsEmailsAsync("ops@test.local");
        var car = await _data.CarAsync();
        var customer = await _data.LicensedCustomerAsync();
        var id = await ConfirmedNowAsync(car, customer);
        var nextNumber = "NEXT-" + Guid.NewGuid().ToString("N")[..8];
        await _data.RawBookingAsync(car, customer, Now.AddDays(3), Now.AddDays(4), BookingStatus.Confirmed, change: b => b.Number = nextNumber);
        Assert.True((await Pickup(id, 10)).IsSuccess);

        _core.Time.Advance(TimeSpan.FromHours(2));
        Assert.True((await Return(id, new HandoverReturnDto { Odometer = 50, DamageNotes = "broken mirror", NeedsRepair = true })).IsSuccess);

        var handover = await HandoverAsync(id, HandoverType.Return);
        await using var db = await _data.DbAsync();
        var record = await db.MaintenanceRecords.SingleAsync(m => m.CarId == car);
        Assert.Equal((record.Id, MaintenanceType.Repair, Now, (DateTimeOffset?)null, "broken mirror"),
            (handover.MaintenanceRecordId ?? 0, record.Type, record.StartDate, record.EndDate, record.Notes));
        var email = await db.Notifications.SingleAsync(n => n.TemplateKey == NotificationTemplateKeys.MaintenanceOverlapsBookings && n.RelatedEntityId == record.Id);
        Assert.Contains(nextNumber, email.Body);
        Assert.DoesNotContain((await _data.LoadAsync(id)).Number, email.Body); // the returned booking is not affected

        // The car is blocked until the repair is closed.
        var create = await _data.Bookings().CreateAsync(new BookingRequestDto
        {
            CarId = car, CustomerId = customer, PickupLocal = _data.LocalAt(10, 10), ReturnLocal = _data.LocalAt(11, 10),
        });
        Assert.Equal(BookingErrors.CarNotAvailable, create.Errors.Single().Code);
    }

    [Fact]
    public async Task Two_pickups_of_one_booking_let_exactly_one_win_and_a_stale_version_is_refused()
    {
        var id = await ConfirmedNowAsync(await _data.CarAsync(), await _data.LicensedCustomerAsync());
        var seen = await _data.VersionAsync(id);

        var results = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
            _data.Bookings().PickupAsync(id, new HandoverPickupDto { Odometer = 10 }, seen))));

        Assert.Single(results, r => r.IsSuccess);
        Assert.All(results.Where(r => r.IsFailure), r => Assert.Equal(CommonErrors.ConcurrencyConflict, r.Errors.Single().Code));
        Assert.Equal(CommonErrors.ConcurrencyConflict, (await _data.Bookings().ReturnAsync(id, new HandoverReturnDto { Odometer = 20 }, seen)).Errors.Single().Code);
        await using var db = await _data.DbAsync();
        Assert.Equal(1, await db.Handovers.CountAsync(h => h.BookingId == id));
    }

    [Fact]
    public async Task Photos_are_limited_images_and_only_admin_removes_them()
    {
        var id = await ConfirmedNowAsync(await _data.CarAsync(), await _data.LicensedCustomerAsync());
        Assert.True((await Pickup(id, 0)).IsSuccess);
        var handover = (await HandoverAsync(id, HandoverType.Pickup)).Id;

        Assert.Equal(UploadErrors.TypeNotAllowed, (await Upload(handover, "%PDF-1.4 x"u8.ToArray())).Errors.Single().Code);
        Assert.Equal(UploadErrors.TooLarge, (await Upload(handover, new byte[8 * 1024 * 1024 + 1])).Errors.Single().Code);
        for (var i = 0; i < 12; i++)
        {
            Assert.True((await Upload(handover, UploadRulesTests.Png)).IsSuccess);
        }

        Assert.Equal(HandoverErrors.TooManyPhotos, (await Upload(handover, UploadRulesTests.Png)).Errors.Single().Code);

        var details = (await _data.Bookings().GetAsync(id)).Value;
        var photo = details.Handovers.Single().Photos[0];
        Assert.Equal(12, details.Handovers.Single().Photos.Count);
        Assert.Equal(CommonErrors.Forbidden, (await _data.Bookings().DeleteHandoverPhotoAsync(handover, photo.Id)).Errors.Single().Code);
        _data.ActAsStaff(AppRoles.Admin);
        Assert.True((await _data.Bookings().DeleteHandoverPhotoAsync(handover, photo.Id)).IsSuccess);
        _data.ActAsStaff();
    }

    [Fact]
    public async Task Accountant_cannot_record_handovers_and_details_show_them()
    {
        var id = await ConfirmedNowAsync(await _data.CarAsync(), await _data.LicensedCustomerAsync());
        _data.ActAsStaff(AppRoles.Accountant);
        try
        {
            Assert.Equal(CommonErrors.Forbidden, (await Pickup(id, 0)).Errors.Single().Code);
            Assert.Equal(CommonErrors.Forbidden, (await _data.Bookings().PreviewReturnAsync(id, null)).Errors.Single().Code);
        }
        finally
        {
            _data.ActAsStaff();
        }

        Assert.True((await Pickup(id, 42)).IsSuccess);
        var details = (await _data.Bookings().GetAsync(id)).Value;
        Assert.True(details.Actions.Return);
        Assert.False(details.Actions.Pickup);
        Assert.Equal((HandoverType.Pickup, 42), (details.Handovers.Single().Type, details.Handovers.Single().Odometer));
    }

    private Task<Result> Pickup(int id, int odometer) => PickupWithVersionAsync(id, odometer);

    private async Task<Result> PickupWithVersionAsync(int id, int odometer) =>
        await _data.Bookings().PickupAsync(id, new HandoverPickupDto { Odometer = odometer }, await _data.VersionAsync(id));

    private async Task<Result> Return(int id, HandoverReturnDto dto) =>
        await _data.Bookings().ReturnAsync(id, dto, await _data.VersionAsync(id));

    private async Task<Result<AttachmentDto>> Upload(int handoverId, byte[] bytes) =>
        await _data.Bookings().UploadHandoverPhotoAsync(handoverId, "photo.png", new MemoryStream(bytes));

    /// <summary>A Confirmed booking whose pickup was an hour ago (pickup is allowed now).</summary>
    private Task<int> ConfirmedNowAsync(int car, int customer, DateTimeOffset? expiresAt = null) =>
        _data.RawBookingAsync(car, customer, Now.AddHours(-1), Now.AddDays(1), BookingStatus.Confirmed, expiresAt);

    private async Task<int> CarWithMileageAsync(int mileage)
    {
        var car = await _data.CarAsync();
        await using var db = await _data.DbAsync();
        (await db.Cars.SingleAsync(c => c.Id == car)).Mileage = mileage;
        await db.SaveChangesAsync();
        return car;
    }

    private async Task<Handover> HandoverAsync(int bookingId, HandoverType type)
    {
        await using var db = await _data.DbAsync();
        return await db.Handovers.AsNoTracking().SingleAsync(h => h.BookingId == bookingId && h.Type == type);
    }
}
