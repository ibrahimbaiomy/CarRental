using CarRental.Core.Data;

namespace CarRental.Core.Bookings;

/// <summary>Booking numbers "BK-{company-local year}-{counter:000000}" from a sequence (D29).</summary>
public static class BookingNumbers
{
    public const string SequenceName = "BookingNumbers";

    public static async Task<string> NextAsync(AppDbContext db, int localYear, CancellationToken cancellationToken = default) =>
        Format(localYear, await SequenceNumbers.NextAsync(db, SequenceName, cancellationToken));

    public static string Format(int localYear, long counter) => SequenceNumbers.Format("BK", localYear, counter);
}
