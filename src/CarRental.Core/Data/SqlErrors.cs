using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Data;

/// <summary>SQL Server specific error checks (D7: keep provider-specific code isolated).</summary>
public static class SqlErrors
{
    /// <summary>2601 = duplicate key in unique index, 2627 = unique constraint violation.</summary>
    public static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
