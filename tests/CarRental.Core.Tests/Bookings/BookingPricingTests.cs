using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace CarRental.Core.Tests.Bookings;

public class BookingPricingTests
{
    [Theory]
    // D25: nothing within the grace; then hours from the booked return, rounded up, capped at a day rate per 24 hours.
    [InlineData(60, 60, 0, 0)]       // exactly at the end of the grace
    [InlineData(61, 60, 2, 200)]     // 1 h 01 min late: 2 hours
    [InlineData(120, 60, 2, 200)]
    [InlineData(30, 0, 1, 100)]      // no grace: any lateness counts
    [InlineData(15 * 60, 60, 15, 1000)] // 15 h x 100 = 1500, capped at the day rate 1000
    [InlineData(30 * 60, 60, 30, 1600)] // 24 h capped at 1000 + 6 h x 100
    [InlineData(-90, 60, 0, 0)]      // early return: no fee
    public void Late_fee_counts_rounded_up_hours_after_the_grace_with_a_daily_cap(int minutesLate, int grace, int hours, decimal fee)
    {
        var due = new DateTimeOffset(2026, 5, 3, 8, 0, 0, TimeSpan.Zero);

        var result = BookingPricing.LateFee(due, due.AddMinutes(minutesLate), grace, feePerHour: 100m, dayRate: 1000m);

        Assert.Equal((hours, fee), result);
    }

    [Theory]
    // Europe/Berlin: return due 01:00 local. Spring forward (2026-03-29): back at 04:00 local is 3 wall-clock
    // hours but 2 real hours. Fall back (2026-10-25): back at 03:00 local is 2 wall-clock hours but 3 real hours.
    [InlineData("2026-03-29T00:00:00Z", "2026-03-29T02:00:00Z", 2)]
    [InlineData("2026-10-24T23:00:00Z", "2026-10-25T02:00:00Z", 3)]
    public void Late_hours_use_real_elapsed_time_across_dst(string dueUtc, string actualUtc, int expected)
    {
        var result = BookingPricing.LateFee(DateTimeOffset.Parse(dueUtc), DateTimeOffset.Parse(actualUtc), 0, 50m, 10_000m);

        Assert.Equal((expected, expected * 50m), result);
    }

    [Theory]
    // D25 examples: 10:00 -> next day 11:00 is 1 day with 60 grace minutes, 2 days with 0.
    [InlineData("2026-05-01T10:00", "2026-05-02T11:00", 60, 1)]
    [InlineData("2026-05-01T10:00", "2026-05-02T11:00", 0, 2)]
    [InlineData("2026-05-01T10:00", "2026-05-02T11:01", 60, 2)]
    [InlineData("2026-05-01T10:00", "2026-05-02T10:00", 0, 1)]
    [InlineData("2026-05-01T10:00", "2026-05-04T10:00", 60, 3)]
    [InlineData("2026-05-01T10:00", "2026-05-01T14:00", 60, 1)] // shorter than a day: still 1
    public void Rental_days_count_24_hour_blocks_beyond_the_grace(string pickup, string returnAt, int grace, int expected)
    {
        Assert.Equal(expected, BookingPricing.RentalDays(DateTime.Parse(pickup), DateTime.Parse(returnAt), grace));
    }

    [Theory]
    // Europe/Berlin: spring forward 2026-03-29 02:00 -> 03:00 (23 real hours), fall back 2026-10-25 (25 real hours).
    [InlineData("2026-03-28T09:00:00Z", "2026-03-29T08:00:00Z")]
    [InlineData("2026-10-24T08:00:00Z", "2026-10-25T09:00:00Z")]
    public void Ten_to_ten_across_a_dst_night_is_one_day_on_local_wall_clock(string pickupUtc, string returnUtc)
    {
        var clock = new Clock(new FakeTimeProvider(), new BerlinSettings());

        var pickupLocal = clock.ToLocal(DateTimeOffset.Parse(pickupUtc)).DateTime;
        var returnLocal = clock.ToLocal(DateTimeOffset.Parse(returnUtc)).DateTime;

        Assert.Equal(new TimeOnly(10, 0), TimeOnly.FromDateTime(pickupLocal));
        Assert.Equal(new TimeOnly(10, 0), TimeOnly.FromDateTime(returnLocal));
        Assert.Equal(1, BookingPricing.RentalDays(pickupLocal, returnLocal, graceMinutes: 0));
    }

    [Fact]
    public void Quote_adds_the_driver_per_day_and_rounds_tax_half_away_from_zero()
    {
        // 3 days x (333.35 + 100) = 1300.05; 14% = 182.007 -> 182.01
        var quote = BookingPricing.Quote(3, 333.35m, withDriver: true, driverDailyFee: 100m, taxPercent: 14m);

        Assert.Equal(1300.05m, quote.Subtotal);
        Assert.Equal(182.01m, quote.TaxAmount);
        Assert.Equal(1482.06m, quote.TotalAmount);
    }

    [Fact]
    public void Driver_fee_is_ignored_without_driver_and_zero_tax_is_allowed()
    {
        var quote = BookingPricing.Quote(2, 500m, withDriver: false, driverDailyFee: 150m, taxPercent: 0m);

        Assert.Equal(1000m, quote.Subtotal);
        Assert.Equal(0m, quote.TaxAmount);
        Assert.Equal(1000m, quote.TotalAmount);
    }

    [Fact]
    public void Midpoint_rounds_away_from_zero()
    {
        Assert.Equal(0.13m, BookingPricing.Round(0.125m));
        Assert.Equal(2.68m, BookingPricing.Round(2.675m));
    }

    [Theory]
    [InlineData(CancellationFeeMode.Percent, 10, 1000, true, 14, 100, 14)]
    [InlineData(CancellationFeeMode.Percent, 10, 1000, false, 14, 100, 0)]
    [InlineData(CancellationFeeMode.Fixed, 250, 1000, true, 14, 250, 35)]
    [InlineData(CancellationFeeMode.Fixed, 5000, 1000, true, 14, 1000, 140)] // capped at the subtotal
    [InlineData(CancellationFeeMode.Percent, 100, 999.99, true, 0, 999.99, 0)]
    [InlineData(CancellationFeeMode.Percent, 12.5, 333.33, true, 14, 41.67, 5.83)]
    public void Cancellation_fee_uses_mode_value_cap_and_taxable_flag(
        CancellationFeeMode mode, double value, double subtotal, bool taxable, double taxPercent, double expectedFee, double expectedTax)
    {
        var charge = BookingPricing.CancellationFee(mode, (decimal)value, (decimal)subtotal, taxable, (decimal)taxPercent);

        Assert.Equal((decimal)expectedFee, charge.Fee);
        Assert.Equal((decimal)expectedTax, charge.Tax);
    }

    [Fact]
    public void Number_format_has_the_year_and_six_digits()
    {
        Assert.Equal("BK-2026-000123", BookingNumbers.Format(2026, 123));
        Assert.Equal("BK-2027-1234567", BookingNumbers.Format(2027, 1_234_567));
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

public class BookingNumberSequenceTests : IClassFixture<CoreServicesFixture>
{
    private readonly CoreServicesFixture _core;

    public BookingNumberSequenceTests(CoreServicesFixture core)
    {
        _core = core;
    }

    [Fact]
    public async Task Sequence_gives_increasing_unique_numbers()
    {
        await using var db = await _core.CreateDbContextAsync();

        var first = await BookingNumbers.NextAsync(db, 2026);
        var second = await BookingNumbers.NextAsync(db, 2026);

        Assert.StartsWith("BK-2026-", first);
        Assert.True(string.CompareOrdinal(second, first) > 0);
        Assert.NotEqual(first, second);
    }
}
