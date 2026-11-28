using CarRental.Core.Bookings;
using CarRental.Core.Handovers;
using CarRental.Core.Tests.Infrastructure;

namespace CarRental.Core.Tests.Bookings;

// D25: a booking uses the GraceMinutes saved at creation everywhere (extension days, no-show, late billing),
// never the current setting. Each test changes the setting after creating the booking and restores it.
public class SavedGraceTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public SavedGraceTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    [Fact]
    public async Task Extension_counts_days_with_the_saved_grace()
    {
        var created = await _data.Bookings().CreateAsync(new BookingRequestDto
        {
            CarId = await _data.CarAsync(dailyPrice: 1000m),
            CustomerId = await _data.LicensedCustomerAsync(),
            PickupLocal = _data.LocalAt(3, 10),
            ReturnLocal = _data.LocalAt(4, 10),
            ConfirmNow = true,
        });
        var id = created.Value.Id;

        await WithGraceSettingAsync(0, async () =>
        {
            // Two days and one hour: 2 days with the saved 60 minutes (it would be 3 with the setting's 0).
            Assert.True((await _data.Bookings().ExtendAsync(id, _data.LocalAt(5, 11), await _data.VersionAsync(id))).IsSuccess);
            var b = await _data.LoadAsync(id);
            Assert.Equal((60, 2, 2000m), (b.GraceMinutes, b.RentalDays, b.Subtotal));
        });
    }

    [Fact]
    public async Task No_show_waits_for_the_saved_grace()
    {
        var customer = await _data.LicensedCustomerAsync();
        var saved120 = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddMinutes(-90), Now.AddDays(1),
            BookingStatus.Confirmed, change: b => b.GraceMinutes = 120);
        var saved30 = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddMinutes(-45), Now.AddDays(1),
            BookingStatus.Confirmed, change: b => b.GraceMinutes = 30);

        // The setting stays 60: 90 minutes late is too early for a saved 120, 45 minutes is enough for a saved 30.
        Assert.False((await _data.Bookings().GetAsync(saved120)).Value.Actions.NoShow);
        Assert.Equal(BookingErrors.NoShowTooEarly, (await NoShow(saved120)).Errors.Single().Code);
        Assert.True((await _data.Bookings().GetAsync(saved30)).Value.Actions.NoShow);
        Assert.True((await NoShow(saved30)).IsSuccess);
    }

    [Fact]
    public async Task Late_billing_uses_the_saved_grace()
    {
        var id = await _data.RawBookingAsync(await _data.CarAsync(), await _data.LicensedCustomerAsync(), Now.AddDays(-1), Now.AddMinutes(-90),
            BookingStatus.PickedUp, change: b => { b.GraceMinutes = 120; b.LateFeePerHour = 50m; b.DailyPrice = 1000m; });

        await WithGraceSettingAsync(0, async () =>
        {
            // 90 minutes late is inside the saved 120-minute grace: no fee, although the setting is now 0.
            Assert.True((await _data.Bookings().ReturnAsync(id, new HandoverReturnDto(), await _data.VersionAsync(id))).IsSuccess);
            var b = await _data.LoadAsync(id);
            Assert.Equal((0, 0m), (b.LateHours, b.LateFeeAmount));
        });
    }

    private async Task<CarRental.Core.Common.Result> NoShow(int id) =>
        await _data.Bookings().MarkNoShowAsync(id, "Did not come", await _data.VersionAsync(id));

    private async Task WithGraceSettingAsync(int grace, Func<Task> test)
    {
        await _data.UpdateSettingsAsync(s => s.GraceMinutes = grace);
        try
        {
            await test();
        }
        finally
        {
            await _data.UpdateSettingsAsync(s => s.GraceMinutes = 60);
        }
    }
}
