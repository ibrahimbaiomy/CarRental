using System.Globalization;
using CarRental.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace CarRental.Core.Bookings;

/// <summary>
/// Booking numbers from a database sequence (D29): "BK-{company-local year}-{counter:000000}". The counter
/// never resets, so numbers stay unique across years. SQL Server specific (D7): NEXT VALUE FOR.
/// </summary>
public static class BookingNumbers
{
    public const string SequenceName = "BookingNumbers";

    public static async Task<string> NextAsync(AppDbContext db, int localYear, CancellationToken cancellationToken = default)
    {
        // Plain command: EF would wrap SqlQueryRaw in a subquery, where NEXT VALUE FOR is not allowed.
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT NEXT VALUE FOR [{SequenceName}]";
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        var next = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        return Format(localYear, next);
    }

    public static string Format(int localYear, long counter) =>
        string.Create(CultureInfo.InvariantCulture, $"BK-{localYear}-{counter:000000}");
}
