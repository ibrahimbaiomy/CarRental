namespace CarRental.Core.Demo;

/// <summary>
/// Time source of a demo deployment (D53): the real time, shifted only inside the demo seed's own async
/// flow so past bookings, handovers and payments happen through the services at their own moment. Other
/// requests always see the real time. Registered by the host only when <c>Demo:Seed</c> is on.
/// </summary>
public sealed class DemoTimeProvider : TimeProvider
{
    private static readonly AsyncLocal<TimeSpan> Offset = new();
    private readonly TimeProvider _inner;

    public DemoTimeProvider(TimeProvider inner)
    {
        _inner = inner;
    }

    public override DateTimeOffset GetUtcNow() => _inner.GetUtcNow() + Offset.Value;

    public override TimeZoneInfo LocalTimeZone => _inner.LocalTimeZone;

    public override long TimestampFrequency => _inner.TimestampFrequency;

    public override long GetTimestamp() => _inner.GetTimestamp();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        _inner.CreateTimer(callback, state, dueTime, period);

    internal DateTimeOffset RealUtcNow => _inner.GetUtcNow();

    /// <summary>
    /// Moves "now" to <paramref name="instant"/> (null = real time) for the calling async flow. Synchronous on
    /// purpose: the value set here stays for the rest of the caller's async method and everything it awaits.
    /// </summary>
    internal void TravelTo(DateTimeOffset? instant) =>
        Offset.Value = instant is null ? TimeSpan.Zero : instant.Value - _inner.GetUtcNow();
}
