using System.Globalization;
using CarRental.Core.Settings;
using CarRental.Web.Infrastructure.Bookings;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CarRental.Web.Tests.Public;

/// <summary>D67: the generated rental terms, in Arabic and English, each setting on and off.</summary>
public class RentalTermsTextTests
{
    private static readonly IStringLocalizer L = new ResourceManagerStringLocalizerFactory(
            Options.Create(new LocalizationOptions { ResourcesPath = "Resources" }), NullLoggerFactory.Instance)
        .Create(typeof(CarRental.Web.SharedResource));

    private const string Nbsp = " ";

    private static RentalTermsDto Off(int minHours = 24) =>
        new(minHours, null, 21, false, 0m, null, null, 0m, null, null);

    private static List<string> Lines(string culture, RentalTermsDto t)
    {
        var previous = CultureInfo.CurrentUICulture;
        var previousFormat = CultureInfo.CurrentCulture;
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = culture == "ar" ? CarRental.Core.Common.DisplayCultures.Arabic : CultureInfo.GetCultureInfo("en-US");
        try
        {
            return RentalTermsText.Lines(L, t).ToList();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            CultureInfo.CurrentCulture = previousFormat;
        }
    }

    [Fact]
    public void Everything_off_gives_the_minimum_duration_and_the_licence_only()
    {
        var en = Lines("en", Off());
        Assert.Equal(["The minimum rental is one day (24 hours).",
            "Renters must be at least 21 years old on the pickup day and hold a driving licence valid through the return date, with complete details in their profile (national ID or passport number, licence number and expiry, date of birth); our staff check the originals at pickup."], en);

        var ar = Lines("ar", Off());
        Assert.Equal(2, ar.Count);
        Assert.Equal("أقل مدة للإيجار يوم واحد (24 ساعة).", ar[0]);
        Assert.StartsWith("يجب ألا يقل عمر المستأجر عن 21 سنة", ar[1]);
        Assert.DoesNotContain("سائق", ar[1]);
    }

    [Theory]
    [InlineData(48, "The minimum rental is 2 days.", "أقل مدة للإيجار 2 أيام.")]
    [InlineData(36, "The minimum rental is 36 hours.", "أقل مدة للإيجار 36 ساعة.")]
    public void The_minimum_duration_is_in_days_or_hours(int hours, string en, string ar)
    {
        Assert.Equal(en, Lines("en", Off(hours))[0]);
        Assert.Equal(ar, Lines("ar", Off(hours))[0]);
    }

    [Fact]
    public void Late_return_shows_the_grace_and_the_fee_or_no_grace()
    {
        var withGrace = Off() with { LateReturn = new LateReturnTermDto(60, 50m) };
        Assert.Equal($"Please return the car on time. Up to 60 minutes late is free; after that, late return costs 50{Nbsp}EGP per hour (part of an hour counts as a whole hour), at most one day's rent for each day late.",
            Lines("en", withGrace)[1]);
        Assert.Contains($"التأخير حتى 60 دقيقة بلا رسوم، وبعد ذلك تُحتسب رسوم تأخير 50{Nbsp}ج.م عن كل ساعة", Lines("ar", withGrace)[1]);

        var noGrace = Off() with { LateReturn = new LateReturnTermDto(0, 50m) };
        Assert.StartsWith($"Please return the car on time. Late return costs 50{Nbsp}EGP per hour", Lines("en", noGrace)[1]);
        Assert.DoesNotContain("minutes", Lines("en", noGrace)[1]);
    }

    [Fact]
    public void The_driver_service_adds_the_driver_rule_and_its_fee()
    {
        var on = Off() with { DriverWhenLicenseFails = true, DriverDailyFee = 300m };
        var en = Lines("en", on);
        Assert.EndsWith("Otherwise the booking includes a driver.", en[1]);
        Assert.Equal($"You can add a driver to the booking for 300{Nbsp}EGP per day.", en[2]);
        var ar = Lines("ar", on);
        Assert.EndsWith("وإن لم تتحقق هذه الشروط يُضاف سائق إلى الحجز.", ar[1]);
        Assert.Equal($"يمكنك إضافة سائق إلى الحجز مقابل 300{Nbsp}ج.م في اليوم.", ar[2]);

        Assert.Equal("You can add a driver to the booking at no extra charge.", Lines("en", on with { DriverDailyFee = 0m })[2]);
    }

    [Fact]
    public void The_deposit_shows_this_cars_amount_and_none_when_zero()
    {
        var en = Lines("en", Off() with { DepositAmount = 2000m });
        Assert.Equal($"A refundable security deposit of 2,000{Nbsp}EGP is collected by our staff at pickup (never online) and refunded at return, less anything still owed.", en[2]);
        Assert.Contains($"مبلغ تأمين مسترد قدره 2,000{Nbsp}ج.م", Lines("ar", Off() with { DepositAmount = 2000m })[2]);
        Assert.DoesNotContain(Lines("en", Off()), l => l.Contains("deposit"));
    }

    [Fact]
    public void Delivery_shows_both_fees_and_free_ones()
    {
        var en = Lines("en", Off() with { Delivery = new DeliveryTermDto(150m, 0m) });
        Assert.Equal($"We can deliver the car to your address at pickup (150{Nbsp}EGP) and collect it from your address at return (free).", en[2]);
        Assert.Equal($"يمكننا توصيل السيارة إلى عنوانك عند الاستلام (150{Nbsp}ج.م) واستلامها من عنوانك عند الإرجاع (مجانًا).",
            Lines("ar", Off() with { Delivery = new DeliveryTermDto(150m, 0m) })[2]);
        Assert.DoesNotContain(Lines("en", Off()), l => l.Contains("deliver"));
    }

    [Fact]
    public void Tax_adds_one_note_only_when_a_fee_is_shown()
    {
        var taxed = Off() with { TaxPercent = 14m, DepositAmount = 2000m };
        Assert.DoesNotContain(Lines("en", taxed), l => l.Contains("tax")); // the deposit is not taxed

        var withFee = taxed with { LateReturn = new LateReturnTermDto(60, 50m), DriverDailyFee = 300m };
        Assert.Single(Lines("en", withFee), l => l.Contains("tax"));
        Assert.Equal("The fees above are before tax (14%).", Lines("en", withFee)[^1]);
        Assert.Equal("الرسوم المذكورة قبل الضريبة (14%).", Lines("ar", withFee)[^1]);
    }

    [Fact]
    public void Additional_terms_follow_the_page_language_or_fall_back()
    {
        var t = Off() with { AdditionalTermsAr = "ممنوع التدخين.", AdditionalTermsEn = null };
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Equal("ممنوع التدخين.", RentalTermsText.Additional(t));
            Assert.Null(RentalTermsText.Additional(Off()));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
