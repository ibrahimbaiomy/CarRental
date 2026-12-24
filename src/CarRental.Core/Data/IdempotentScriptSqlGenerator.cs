using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Update;

namespace CarRental.Core.Data;

/// <summary>
/// Makes <c>dotnet ef migrations script --idempotent</c> usable with our raw SQL migrations (D73). SQL Server compiles
/// a whole batch before running it, so an UPDATE of a column that the same migration adds fails with "Invalid column
/// name". Raw SQL is wrapped in EXEC, as EF already does for its own data and index statements. Only the idempotent
/// script changes; migrations applied by the app run exactly as before.
/// </summary>
public sealed class IdempotentScriptSqlGenerator : SqlServerMigrationsSqlGenerator
{
    public IdempotentScriptSqlGenerator(MigrationsSqlGeneratorDependencies dependencies, ICommandBatchPreparer commandBatchPreparer)
        : base(dependencies, commandBatchPreparer)
    {
    }

    protected override void Generate(SqlOperation operation, IModel? model, MigrationCommandListBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (Options.HasFlag(MigrationsSqlGenerationOptions.Idempotent))
        {
            operation = new SqlOperation
            {
                Sql = $"EXEC(N'{operation.Sql.Replace("'", "''", StringComparison.Ordinal)}');",
                SuppressTransaction = operation.SuppressTransaction,
            };
        }

        base.Generate(operation, model, builder);
    }
}
