using CarRental.Core.Common;
using CarRental.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace CarRental.Core.Tests.Common;

public class ClockTests
{
    // Europe/Berlin has stable, well-known DST rules: 2026-03-29 02:00 -> 03:00, 2026-10-25 03:00 -> 02:00.
    private const string Berlin = "Europe/Berlin";

    [Fact]
    public void ToUtc_converts_normal_local_time()
    {
        var clock = CreateClock(Berlin);

        var result = clock.ToUtc(new DateTime(2026, 1, 15, 10, 0, 0));

        Assert.True(result.IsSuccess);
        Assert.Equal(new DateTimeOffset(2026, 1, 15, 9, 0, 0, TimeSpan.Zero), result.Value);
        Assert.Equal(TimeSpan.Zero, result.Value.Offset);
    }

    [Fact]
    public void ToUtc_rejects_time_in_the_spring_forward_gap()
    {
        var clock = CreateClock(Berlin);

        var result = clock.ToUtc(new DateTime(2026, 3, 29, 2, 30, 0));

        Assert.True(result.IsFailure);
        Assert.Equal(ClockErrors.InvalidLocalTime, result.Errors.Single().Code);
    }

    [Fact]
    public void ToUtc_takes_the_earlier_instant_for_an_ambiguous_time()
    {
        var clock = CreateClock(Berlin);

        // 02:30 happens twice: first at +02:00 (00:30 UTC), then at +01:00 (01:30 UTC).
        var result = clock.ToUtc(new DateTime(2026, 10, 25, 2, 30, 0));

        Assert.True(result.IsSuccess);
        Assert.Equal(new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero), result.Value);
    }

    [Fact]
    public void ToLocal_uses_the_offset_at_that_instant()
    {
        var clock = CreateClock(Berlin);

        var summer = clock.ToLocal(new DateTimeOffset(2026, 7, 1, 8, 0, 0, TimeSpan.Zero));
        var winter = clock.ToLocal(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));

        Assert.Equal(new DateTime(2026, 7, 1, 10, 0, 0), summer.DateTime);
        Assert.Equal(new DateTime(2026, 12, 1, 9, 0, 0), winter.DateTime);
    }

    [Fact]
    public void Today_is_the_company_local_day()
    {
        // 23:30 UTC on Jan 15 is already Jan 16 in Berlin.
        var clock = CreateClock(Berlin, new DateTimeOffset(2026, 1, 15, 23, 30, 0, TimeSpan.Zero));

        Assert.Equal(new DateOnly(2026, 1, 16), clock.Today);
    }

    [Fact]
    public void Local_day_range_is_23_hours_on_spring_forward_day_and_25_on_fall_back_day()
    {
        var clock = CreateClock(Berlin);

        var spring = clock.GetUtcRange(new DateOnly(2026, 3, 29));
        var autumn = clock.GetUtcRange(new DateOnly(2026, 10, 25));

        Assert.Equal(TimeSpan.FromHours(23), spring.EndUtc - spring.StartUtc);
        Assert.Equal(TimeSpan.FromHours(25), autumn.EndUtc - autumn.StartUtc);
        Assert.Equal(new DateTimeOffset(2026, 3, 28, 23, 0, 0, TimeSpan.Zero), spring.StartUtc);
    }

    [Fact]
    public void Default_company_zone_Africa_Cairo_resolves()
    {
        var clock = CreateClock("Africa/Cairo");

        // January is standard time in Cairo (UTC+2).
        var result = clock.ToUtc(new DateTime(2026, 1, 15, 10, 0, 0));

        Assert.Equal(new DateTimeOffset(2026, 1, 15, 8, 0, 0, TimeSpan.Zero), result.Value);
    }

    [Fact]
    public void Gap_and_ambiguity_rules_hold_for_Cairo_with_the_installed_tzdata()
    {
        var clock = CreateClock("Africa/Cairo");
        var zone = clock.TimeZone;

        // Do not hardcode DST dates (D52): scan 2026 for whatever transitions the server's tzdata has.
        for (var t = new DateTime(2026, 1, 1); t < new DateTime(2027, 1, 1); t = t.AddMinutes(30))
        {
            var result = clock.ToUtc(t);
            if (zone.IsInvalidTime(t))
            {
                Assert.True(result.IsFailure);
            }
            else if (zone.IsAmbiguousTime(t))
            {
                var earlier = new DateTimeOffset(t, zone.GetAmbiguousTimeOffsets(t).Max());
                Assert.Equal(earlier.ToUniversalTime(), result.Value);
            }
            else
            {
                Assert.Equal(t, clock.ToLocal(result.Value).DateTime);
            }
        }
    }

    [Theory]
    [InlineData("Africa/Cairo", true)]
    [InlineData("Egypt Standard Time", true)]
    [InlineData("Mars/Olympus_Mons", false)]
    [InlineData("", false)]
    public void Only_known_time_zones_are_accepted(string zoneId, bool valid)
    {
        Assert.Equal(valid, RentalSettingsRules.IsKnownTimeZone(zoneId));

    }

    private static Clock CreateClock(string zoneId, DateTimeOffset? now = null)
    {
        var time = new FakeTimeProvider(now ?? new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        return new Clock(time, new FixedSettings(zoneId));
    }

    private sealed class FixedSettings : IRuntimeSettings
    {
        public FixedSettings(string timeZoneId)
        {
            TimeZoneId = timeZoneId;
        }

        public string TimeZoneId { get; }

        public bool LanguageSwitcherVisible => true;

        public string DefaultLanguage => "ar";

        public string? LogoPath => null;

        public BrandTheme BrandTheme => BrandThemes.Default;

        public CompanyContact Contact => CompanyContact.None;

        public string? CompanyName(string language) => null;
    }
}
