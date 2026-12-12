using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace CarRental.Core.Tests.Bookings;

public class BookingRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 1, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_normal_request_passes()
    {
        Assert.Empty(Check("2026-05-03T10:00", "2026-05-04T10:00", online: true));
    }

    [Theory]
    [InlineData("2026-05-03T10:15", "2026-05-04T10:30")]
    [InlineData("2026-05-03T10:00", "2026-05-04T10:45")]
    public void Times_must_be_on_30_minute_steps(string pickup, string ret)
    {
        Assert.Contains(Check(pickup, ret, online: false), e => e.Code == BookingErrors.InvalidTimeStep);
    }

    [Fact]
    public void Return_must_be_after_pickup()
    {
        Assert.Equal([BookingErrors.ReturnNotAfterPickup], Check("2026-05-03T10:00", "2026-05-03T10:00", online: false).Select(e => e.Code));
    }

    [Fact]
    public void Pickup_cannot_be_in_the_past_even_for_staff()
    {
        Assert.Contains(Check("2026-04-30T10:00", "2026-05-02T10:00", online: false), e => e.Code == BookingErrors.PickupInPast);
    }

    [Fact]
    public void Online_bookings_need_the_lead_time_and_staff_are_exempt()
    {
        // Now is 06:00 UTC; pickup 07:00 UTC is within the 120-minute lead time.
        Assert.Contains(Check("2026-05-01T07:00", "2026-05-02T07:00", online: true), e => e.Code == BookingErrors.TooSoon);
        Assert.Empty(Check("2026-05-01T07:00", "2026-05-02T07:00", online: false));
    }

    [Fact]
    public void Shorter_than_the_minimum_hours_is_rejected()
    {
        Assert.Contains(Check("2026-05-03T10:00", "2026-05-04T09:30", online: false), e => e.Code == BookingErrors.TooShort);
    }

    [Fact]
    public void Ten_to_ten_across_spring_forward_is_24_clock_hours_and_allowed()
    {
        // Europe/Berlin 2026-03-29: 02:00 -> 03:00, so 10:00 to 10:00 is only 23 real hours.
        var errors = CheckBerlin(new DateTime(2026, 3, 28, 10, 0, 0), new DateTime(2026, 3, 29, 10, 0, 0));

        Assert.DoesNotContain(errors, e => e.Code == BookingErrors.TooShort);
    }

    [Fact]
    public void Across_fall_back_the_clock_hours_count_not_the_real_hours()
    {
        // Europe/Berlin 2026-10-25: 03:00 -> 02:00. 10:00 to 10:00 is 25 real hours: allowed;
        // 10:00 to 09:30 is 24.5 real hours but 23.5 clock hours: too short.
        Assert.DoesNotContain(CheckBerlin(new DateTime(2026, 10, 24, 10, 0, 0), new DateTime(2026, 10, 25, 10, 0, 0)), e => e.Code == BookingErrors.TooShort);
        Assert.Contains(CheckBerlin(new DateTime(2026, 10, 24, 10, 0, 0), new DateTime(2026, 10, 25, 9, 30, 0)), e => e.Code == BookingErrors.TooShort);
    }

    private static List<Error> Check(string pickup, string ret, bool online)
    {
        // Local = UTC here; the DST cases below use a real zone.
        var pickupLocal = DateTime.Parse(pickup);
        return BookingRules.CheckLimits(pickupLocal, DateTime.Parse(ret), new DateTimeOffset(pickupLocal, TimeSpan.Zero), Now,
            minRentalHours: 24, minLeadTimeMinutes: 120, online);
    }

    private static List<Error> CheckBerlin(DateTime pickupLocal, DateTime returnLocal)
    {
        var clock = new Clock(new FakeTimeProvider(), new BerlinSettings());
        var pickupUtc = clock.ToUtc(pickupLocal).Value;
        return BookingRules.CheckLimits(pickupLocal, returnLocal, pickupUtc, pickupUtc.AddDays(-7),
            minRentalHours: 24, minLeadTimeMinutes: 120, online: true);
    }

    private sealed class BerlinSettings : IRuntimeSettings
    {
        public string TimeZoneId => "Europe/Berlin";

        public bool LanguageSwitcherVisible => true;

        public string DefaultLanguage => "ar";

        public string? LogoPath => null;

        public BrandTheme BrandTheme => BrandThemes.Default;

        public CompanyContact Contact => CompanyContact.None;

        public string? CompanyName(string language) => null;
    }
}
