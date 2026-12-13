using CarRental.Core.Settings;

namespace CarRental.Core.Tests.Settings;

/// <summary>D67: the booking page's rental terms come from the settings, each part only when it applies.</summary>
public class RentalTermsTests
{
    private static RentalSettings Defaults() => new()
    {
        MinRentalHours = 24, GraceMinutes = 60, LateFeePerHour = 0, MinRenterAge = 21,
        DriverEnabled = false, DriverDailyFee = 300m, DeliveryEnabled = false, DeliveryFee = 150m, CollectionFee = 100m,
        TaxPercent = 0m, TurnaroundMinutes = 60,
    };

    [Fact]
    public void Everything_off_leaves_duration_age_and_licence_only()
    {
        var t = RentalTerms.For(Defaults(), 0m);

        Assert.Equal(24, t.MinRentalHours);
        Assert.Equal(21, t.MinRenterAge);
        Assert.Null(t.LateReturn);
        Assert.False(t.DriverWhenLicenseFails);
        Assert.Equal(0m, t.DepositAmount);
        Assert.Null(t.DriverDailyFee);
        Assert.Null(t.Delivery);
        Assert.Null(t.AdditionalTermsAr);
        Assert.Null(t.AdditionalTermsEn);
    }

    [Fact]
    public void A_late_fee_brings_the_late_return_term_with_the_grace_minutes()
    {
        var s = Defaults();
        s.LateFeePerHour = 50m;
        s.GraceMinutes = 30;

        Assert.Equal(new LateReturnTermDto(30, 50m), RentalTerms.For(s, 0m).LateReturn);
    }

    [Fact]
    public void The_driver_service_brings_the_driver_fee_and_the_driver_when_the_licence_fails()
    {
        var s = Defaults();
        s.DriverEnabled = true;

        var t = RentalTerms.For(s, 0m);
        Assert.True(t.DriverWhenLicenseFails);
        Assert.Equal(300m, t.DriverDailyFee);
    }

    [Fact]
    public void Delivery_brings_both_fees()
    {
        var s = Defaults();
        s.DeliveryEnabled = true;

        Assert.Equal(new DeliveryTermDto(150m, 100m), RentalTerms.For(s, 0m).Delivery);
    }

    [Fact]
    public void The_deposit_is_the_cars_category_amount()
    {
        Assert.Equal(2000m, RentalTerms.For(Defaults(), 2000m).DepositAmount);
        Assert.Equal(0m, RentalTerms.For(Defaults(), -1m).DepositAmount);
    }

    [Fact]
    public void Additional_terms_are_passed_on_and_blank_ones_dropped()
    {
        var s = Defaults();
        s.AdditionalTermsAr = "ممنوع التدخين.";
        s.AdditionalTermsEn = "   ";

        var t = RentalTerms.For(s, 0m);
        Assert.Equal("ممنوع التدخين.", t.AdditionalTermsAr);
        Assert.Null(t.AdditionalTermsEn);
    }
}
