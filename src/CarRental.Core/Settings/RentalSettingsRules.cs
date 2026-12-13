using System.ComponentModel.DataAnnotations;
using CarRental.Core.Common;
using CarRental.Core.Customers;

namespace CarRental.Core.Settings;

public static class SettingsErrors
{
    public const string AutoOnPaymentNeedsBeforeConfirmation = "Settings.AutoOnPaymentNeedsBeforeConfirmation";
    public const string AdvancePercentRequired = "Settings.AdvancePercentRequired";
    public const string PercentFeeOver100 = "Settings.PercentFeeOver100";
    public const string UnknownTimeZone = "Settings.UnknownTimeZone";
    public const string InvalidLanguage = "Settings.InvalidLanguage";
    public const string UnknownBrandTheme = "Settings.UnknownBrandTheme";
    public const string InvalidPageSize = "Settings.InvalidPageSize";
    public const string InvalidOpsEmail = "Settings.InvalidOpsEmail";
    public const string TimeZoneLockedByBookings = "Settings.TimeZoneLockedByBookings";
    public const string NoPaymentGateway = "Settings.NoPaymentGateway";
}

/// <summary>Business rules for settings combinations (D22, D23, D24; Instructions §6). Pure: no database.</summary>
public static class RentalSettingsRules
{
    public const int AdditionalTermsMaxLength = 4000;

    public static IReadOnlyList<Error> Validate(RentalSettingsDto dto)
    {
        var errors = new List<Error>();

        // D23: automatic confirmation needs the payment before confirmation.
        if (dto.ConfirmationMode == ConfirmationMode.AutoOnPayment && dto.OnlinePaymentTiming != OnlinePaymentTiming.BeforeConfirmation)
        {
            errors.Add(new Error(SettingsErrors.AutoOnPaymentNeedsBeforeConfirmation, nameof(dto.ConfirmationMode)));
        }

        if (dto.OnlinePaymentAmount == OnlinePaymentAmount.Advance && dto.AdvancePercent is < 1 or > 100)
        {
            errors.Add(new Error(SettingsErrors.AdvancePercentRequired, nameof(dto.AdvancePercent)));
        }

        if (dto.CancellationFeeMode == CancellationFeeMode.Percent && dto.CancellationFeeValue > 100)
        {
            errors.Add(new Error(SettingsErrors.PercentFeeOver100, nameof(dto.CancellationFeeValue)));
        }

        if (!IsKnownTimeZone(dto.TimeZoneId))
        {
            errors.Add(new Error(SettingsErrors.UnknownTimeZone, nameof(dto.TimeZoneId)));
        }

        if (dto.DefaultLanguage is not (Languages.Arabic or Languages.English))
        {
            errors.Add(new Error(SettingsErrors.InvalidLanguage, nameof(dto.DefaultLanguage)));
        }

        if (!CarRental.Core.Common.PageRequest.PageSizes.Contains(dto.DefaultPageSize))
        {
            errors.Add(new Error(SettingsErrors.InvalidPageSize, nameof(dto.DefaultPageSize)));
        }

        if (!Enum.IsDefined(dto.BrandTheme))
        {
            errors.Add(new Error(SettingsErrors.UnknownBrandTheme, nameof(dto.BrandTheme)));
        }

        var emailCheck = new EmailAddressAttribute();
        if (SplitEmails(dto.OpsEmails).Any(e => !emailCheck.IsValid(e)))
        {
            errors.Add(new Error(SettingsErrors.InvalidOpsEmail, nameof(dto.OpsEmails)));
        }

        return errors;
    }

    /// <summary>D23: automatic confirmation only with the payment before confirmation (the option is disabled otherwise).</summary>
    public static bool AutoConfirmationAllowed(RentalSettingsDto dto) => dto.OnlinePaymentTiming == OnlinePaymentTiming.BeforeConfirmation;

    /// <summary>Paying an advance needs a percent of 1 to 100 first (the option is disabled otherwise).</summary>
    public static bool AdvanceAllowed(RentalSettingsDto dto) => dto.AdvancePercent is >= 1 and <= 100;

    /// <summary>A percent cancellation fee cannot be over 100 (the option is disabled while the value is).</summary>
    public static bool PercentFeeAllowed(RentalSettingsDto dto) => dto.CancellationFeeValue <= 100;

    /// <summary>
    /// Settings auto-save (F): after <paramref name="changedField"/> changed, moves dependent settings so the combination
    /// stays valid, and returns the names of the settings it changed (the screen notes each and saves them together).
    /// Leaving the payment before confirmation turns automatic confirmation back to manual (D23).
    /// </summary>
    public static IReadOnlyList<string> Adjust(RentalSettingsDto dto, string changedField)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (changedField == nameof(RentalSettingsDto.OnlinePaymentTiming)
            && dto.ConfirmationMode == ConfirmationMode.AutoOnPayment
            && !AutoConfirmationAllowed(dto))
        {
            dto.ConfirmationMode = ConfirmationMode.Manual;
            return [nameof(RentalSettingsDto.ConfirmationMode)];
        }

        return [];
    }

    public static bool IsKnownTimeZone(string? id) =>
        !string.IsNullOrWhiteSpace(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id, out _);

    public static IReadOnlyList<string> SplitEmails(string? value) =>
        (value ?? string.Empty)
            .Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
