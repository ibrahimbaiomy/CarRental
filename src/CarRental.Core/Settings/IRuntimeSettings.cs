using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace CarRental.Core.Settings;

/// <summary>
/// Client settings needed before the settings screen exists. Session 1 reads them from configuration
/// (section <c>App</c>); Session 2 switches the implementation to <c>RentalSettings</c> (D22) without
/// changing callers. Reads are synchronous: the Session 2 implementation keeps a cached copy.
/// </summary>
public interface IRuntimeSettings
{
    /// <summary>Company time zone, IANA or Windows id (D52). Default <c>Africa/Cairo</c>.</summary>
    string TimeZoneId { get; }

    /// <summary>Show the ar/en switcher (D21).</summary>
    bool LanguageSwitcherVisible { get; }
}

public sealed class AppOptions
{
    public const string SectionName = "App";

    [Required]
    public string TimeZoneId { get; set; } = "Africa/Cairo";

    public bool LanguageSwitcherVisible { get; set; } = true;
}

/// <summary>Startup validation of the time zone id (D52): the app refuses to start with an unknown zone.</summary>
public sealed class AppOptionsValidator : IValidateOptions<AppOptions>
{
    public ValidateOptionsResult Validate(string? name, AppOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.TimeZoneId))
        {
            return ValidateOptionsResult.Fail("App:TimeZoneId is required.");
        }

        return TimeZoneInfo.TryFindSystemTimeZoneById(options.TimeZoneId, out _)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(
                $"App:TimeZoneId '{options.TimeZoneId}' is not a known time zone on this server (check ICU / tzdata).");
    }
}

internal sealed class ConfigurationRuntimeSettings : IRuntimeSettings
{
    private readonly IOptionsMonitor<AppOptions> _options;

    public ConfigurationRuntimeSettings(IOptionsMonitor<AppOptions> options)
    {
        _options = options;
    }

    public string TimeZoneId => _options.CurrentValue.TimeZoneId;

    public bool LanguageSwitcherVisible => _options.CurrentValue.LanguageSwitcherVisible;
}
