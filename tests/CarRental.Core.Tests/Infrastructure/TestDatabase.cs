using Microsoft.Data.SqlClient;

namespace CarRental.Core.Tests.Infrastructure;

/// <summary>
/// Tests run against a real SQL Server (D37, D46f). Default is LocalDB; set the environment variable
/// CARRENTAL_TEST_SQLSERVER to a server connection string (without Database) to use another server.
/// Each fixture gets its own throwaway database.
/// </summary>
public static class TestDatabase
{
    private const string DefaultServer =
        @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=True";

    public static string CreateConnectionString(string prefix)
    {
        var server = Environment.GetEnvironmentVariable("CARRENTAL_TEST_SQLSERVER");
        var builder = new SqlConnectionStringBuilder(string.IsNullOrWhiteSpace(server) ? DefaultServer : server)
        {
            InitialCatalog = $"CarRentalTests_{prefix}_{Guid.NewGuid():N}",
        };
        return builder.ConnectionString;
    }
}
