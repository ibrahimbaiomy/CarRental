using System.Collections.Concurrent;
using CarRental.Core.Settings;

namespace CarRental.Core.Common;

/// <summary>
/// The only place that converts between UTC and company-local time (D52).
/// All stored date-times are UTC with offset 0. Never use <c>DateTime.Now</c> or <c>ToLocalTime</c>.
/// </summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }

    /// <summary>The company time zone from the <c>TimeZoneId</c> setting.</summary>
    TimeZoneInfo TimeZone { get; }

    /// <summary>Today in the company time zone.</summary>
    DateOnly Today { get; }

    /// <summary>Converts a stored instant to company-local time (the offset is the company offset at that instant).</summary>
    DateTimeOffset ToLocal(DateTimeOffset instant);

    /// <summary>
    /// Converts a company-local wall-clock time entered by a user to UTC (offset 0).
    /// A time that does not exist (spring-forward gap) fails with <see cref="ClockErrors.InvalidLocalTime"/>;
    /// an ambiguous time (fall-back repeat) takes the earlier instant.
    /// </summary>
    Result<DateTimeOffset> ToUtc(DateTime localWallClock);

    /// <summary>UTC range [start, end) of a company-local day, for daily reports and the dashboard.</summary>
    (DateTimeOffset StartUtc, DateTimeOffset EndUtc) GetUtcRange(DateOnly localDay);
}

public static class ClockErrors
{
    public const string InvalidLocalTime = "Time.InvalidLocalTime";
}

public sealed class Clock : IClock
{
    private static readonly ConcurrentDictionary<string, TimeZoneInfo> Zones = new(StringComparer.OrdinalIgnoreCase);

    private readonly TimeProvider _timeProvider;
    private readonly IRuntimeSettings _settings;

    public Clock(TimeProvider timeProvider, IRuntimeSettings settings)
    {
        _timeProvider = timeProvider;
        _settings = settings;
    }

    public DateTimeOffset UtcNow => _timeProvider.GetUtcNow().ToUniversalTime();

    public TimeZoneInfo TimeZone => Zones.GetOrAdd(_settings.TimeZoneId, TimeZoneInfo.FindSystemTimeZoneById);

    public DateOnly Today => DateOnly.FromDateTime(ToLocal(UtcNow).DateTime);

    public DateTimeOffset ToLocal(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, TimeZone);

    public Result<DateTimeOffset> ToUtc(DateTime localWallClock)
    {
        var local = DateTime.SpecifyKind(localWallClock, DateTimeKind.Unspecified);
        var zone = TimeZone;

        if (zone.IsInvalidTime(local))
        {
            return Result<DateTimeOffset>.Failure(ClockErrors.InvalidLocalTime);
        }

        // Ambiguous: the larger offset is the earlier instant (still on daylight time).
        var offset = zone.IsAmbiguousTime(local)
            ? zone.GetAmbiguousTimeOffsets(local).Max()
            : zone.GetUtcOffset(local);

        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    public (DateTimeOffset StartUtc, DateTimeOffset EndUtc) GetUtcRange(DateOnly localDay)
    {
        return (StartOfLocalDayUtc(localDay), StartOfLocalDayUtc(localDay.AddDays(1)));
    }

    private DateTimeOffset StartOfLocalDayUtc(DateOnly day)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue);
        var zone = TimeZone;

        // Some zones skip midnight on DST day (e.g. Cairo 00:00 -> 01:00): the day starts at the first valid minute.
        while (zone.IsInvalidTime(midnight))
        {
            midnight = midnight.AddMinutes(1);
        }

        return ToUtc(midnight).Value;
    }
}
