using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace CarRental.Core.Data;

/// <summary>
/// Document numbers from database sequences (D29): "{prefix}-{company-local year}-{counter:000000}". The
/// counter never resets, so numbers stay unique across years. SQL Server specific (D7): NEXT VALUE FOR.
/// </summary>
public static class SequenceNumbers
{
    public static async Task<long> NextAsync(AppDbContext db, string sequenceName, CancellationToken cancellationToken = default)
    {
        // Plain command: EF would wrap SqlQueryRaw in a subquery, where NEXT VALUE FOR is not allowed.
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT NEXT VALUE FOR [{sequenceName}]";
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    public static string Format(string prefix, int localYear, long counter) =>
        string.Create(CultureInfo.InvariantCulture, $"{prefix}-{localYear}-{counter:000000}");
}
