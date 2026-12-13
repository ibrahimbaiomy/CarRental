using System.Collections.Concurrent;
using CarRental.Core.Common;

namespace CarRental.Web.Infrastructure.Bookings;

/// <summary>
/// The one-time "request sent" message after /book (D48): nothing goes in the URL. /book is Interactive Server
/// (D1, D67), so it cannot set a cookie; it keeps the booking number here for the signed-in user (a few minutes,
/// one deployment runs one app instance) and /my/bookings takes it once on its server render, so a reload or a
/// later visit shows no message. Lost on a restart, which only loses the message.
/// </summary>
public sealed class SentBookingNotice
{
    /// <summary>The path of the one-time notice cookies (<see cref="PaymentResultNotice"/>).</summary>
    public const string CookiePath = "/my/bookings";

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<int, (string Number, DateTimeOffset Until)> _notices = new();
    private readonly IClock _clock;

    public SentBookingNotice(IClock clock)
    {
        _clock = clock;
    }

    public void Set(int userId, string bookingNumber) =>
        _notices[userId] = (bookingNumber, _clock.UtcNow.Add(Lifetime));

    /// <summary>The booking number when one is waiting and still fresh; removed either way.</summary>
    public string? Take(int? userId) =>
        userId is int id && _notices.TryRemove(id, out var notice) && notice.Until > _clock.UtcNow ? notice.Number : null;
}
