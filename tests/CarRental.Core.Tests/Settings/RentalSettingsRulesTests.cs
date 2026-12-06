using System.ComponentModel.DataAnnotations;
using CarRental.Core.Settings;

namespace CarRental.Core.Tests.Settings;

public class RentalSettingsRulesTests
{
    [Fact]
    public void Defaults_are_valid()
    {
        Assert.Empty(RentalSettingsRules.Validate(Valid()));
        Assert.Empty(ShapeErrors(Valid()));
    }

    [Theory]
    [InlineData(OnlinePaymentTiming.None, false)]
    [InlineData(OnlinePaymentTiming.AfterConfirmation, false)]
    [InlineData(OnlinePaymentTiming.BeforeConfirmation, true)]
    public void AutoOnPayment_requires_payment_before_confirmation(OnlinePaymentTiming timing, bool valid)
    {
        var dto = Valid();
        dto.ConfirmationMode = ConfirmationMode.AutoOnPayment;
        dto.OnlinePaymentTiming = timing;

        AssertRule(dto, SettingsErrors.AutoOnPaymentNeedsBeforeConfirmation, valid);
    }

    [Theory]
    [InlineData(OnlinePaymentAmount.Advance, 0, false)]
    [InlineData(OnlinePaymentAmount.Advance, 1, true)]
    [InlineData(OnlinePaymentAmount.Advance, 100, true)]
    [InlineData(OnlinePaymentAmount.Total, 0, true)]
    public void Advance_percent_is_required_only_for_advance_payments(OnlinePaymentAmount amount, int percent, bool valid)
    {
        var dto = Valid();
        dto.OnlinePaymentAmount = amount;
        dto.AdvancePercent = percent;

        AssertRule(dto, SettingsErrors.AdvancePercentRequired, valid);
    }

    [Theory]
    [InlineData(CancellationFeeMode.Percent, 100.5, false)]
    [InlineData(CancellationFeeMode.Percent, 100, true)]
    [InlineData(CancellationFeeMode.Fixed, 500, true)]
    public void Percent_cancellation_fee_cannot_exceed_100(CancellationFeeMode mode, double value, bool valid)
    {
        var dto = Valid();
        dto.CancellationFeeMode = mode;
        dto.CancellationFeeValue = (decimal)value;

        AssertRule(dto, SettingsErrors.PercentFeeOver100, valid);
    }

    [Theory]
    [InlineData("Africa/Cairo", true)]
    [InlineData("Mars/Olympus_Mons", false)]
    public void Time_zone_must_exist(string zone, bool valid)
    {
        var dto = Valid();
        dto.TimeZoneId = zone;

        AssertRule(dto, SettingsErrors.UnknownTimeZone, valid);
    }

    [Theory]
    [InlineData("ar", true)]
    [InlineData("en", true)]
    [InlineData("fr", false)]
    public void Default_language_is_ar_or_en(string language, bool valid)
    {
        var dto = Valid();
        dto.DefaultLanguage = language;

        AssertRule(dto, SettingsErrors.InvalidLanguage, valid);
    }

    [Theory]
    [InlineData(BrandTheme.Teal, true)]
    [InlineData(BrandTheme.CharcoalAmber, true)]
    [InlineData((BrandTheme)99, false)]
    public void Brand_theme_must_be_one_of_the_designed_themes(BrandTheme theme, bool valid)
    {
        var dto = Valid();
        dto.BrandTheme = theme;

        AssertRule(dto, SettingsErrors.UnknownBrandTheme, valid);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("ops@test.local, Boss@Test.Local;ops@test.local", true)]
    [InlineData("ops@test.local, not-an-email", false)]
    public void Ops_emails_must_all_be_valid(string? emails, bool valid)
    {
        var dto = Valid();
        dto.OpsEmails = emails;

        AssertRule(dto, SettingsErrors.InvalidOpsEmail, valid);
    }

    [Fact]
    public void Ops_emails_are_split_trimmed_and_deduplicated()
    {
        Assert.Equal(["a@x.local", "b@x.local"], RentalSettingsRules.SplitEmails(" a@x.local ; b@x.local,A@X.local\n"));
    }

    [Theory]
    [InlineData(nameof(RentalSettingsDto.GraceMinutes), 1439, true)]
    [InlineData(nameof(RentalSettingsDto.GraceMinutes), 1440, false)]
    [InlineData(nameof(RentalSettingsDto.PendingExpiryMinutes), 4, false)]
    [InlineData(nameof(RentalSettingsDto.PendingExpiryMinutes), 1441, false)]
    [InlineData(nameof(RentalSettingsDto.MinRentalHours), 0, false)]
    [InlineData(nameof(RentalSettingsDto.MinRenterAge), 17, false)]
    [InlineData(nameof(RentalSettingsDto.MinRenterAge), 100, false)]
    [InlineData(nameof(RentalSettingsDto.TaxPercent), 100, true)]
    [InlineData(nameof(RentalSettingsDto.TaxPercent), 100.01, false)]
    [InlineData(nameof(RentalSettingsDto.LateFeePerHour), -1, false)]
    public void Shape_ranges(string property, double value, bool valid)
    {
        var dto = Valid();
        var prop = typeof(RentalSettingsDto).GetProperty(property)!;
        prop.SetValue(dto, prop.PropertyType == typeof(int) ? (object)(int)value : (decimal)value);

        Assert.Equal(valid, !ShapeErrors(dto).Any(r => r.MemberNames.Contains(property)));
    }

    private static void AssertRule(RentalSettingsDto dto, string code, bool valid) =>
        Assert.Equal(valid, !RentalSettingsRules.Validate(dto).Any(e => e.Code == code));

    private static List<ValidationResult> ShapeErrors(RentalSettingsDto dto)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(dto, new ValidationContext(dto), results, validateAllProperties: true);
        return results;
    }

    /// <summary>The defaults of Instructions §6.</summary>
    private static RentalSettingsDto Valid()
    {
        var s = new RentalSettings();
        return new RentalSettingsDto
        {
            GraceMinutes = s.GraceMinutes,
            LateFeePerHour = s.LateFeePerHour,
            TurnaroundMinutes = s.TurnaroundMinutes,
            MinRentalHours = s.MinRentalHours,
            MinLeadTimeMinutes = s.MinLeadTimeMinutes,
            MaxPendingPerCustomer = s.MaxPendingPerCustomer,
            PendingExpiryMinutes = s.PendingExpiryMinutes,
            ConfirmedPaymentDueHours = s.ConfirmedPaymentDueHours,
            TimeZoneId = s.TimeZoneId,
            FreeCancellationHours = s.FreeCancellationHours,
            CancellationFeeMode = s.CancellationFeeMode,
            CancellationFeeValue = s.CancellationFeeValue,
            CancellationFeeTaxable = s.CancellationFeeTaxable,
            TaxPercent = s.TaxPercent,
            DriverEnabled = s.DriverEnabled,
            DriverDailyFee = s.DriverDailyFee,
            ConfirmationMode = s.ConfirmationMode,
            OnlinePaymentTiming = s.OnlinePaymentTiming,
            OnlinePaymentAmount = s.OnlinePaymentAmount,
            AdvancePercent = s.AdvancePercent,
            MinRenterAge = s.MinRenterAge,
            DefaultLanguage = s.DefaultLanguage,
            LanguageSwitcherVisible = s.LanguageSwitcherVisible,
        };
    }
}
