using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Data;

// The CarColorList migration turns the old free-text colors (English or Arabic) into CarColor names.
public class CarColorMigrationTests
{
    [Fact]
    public async Task Free_text_colors_become_list_values_and_anything_else_becomes_Other()
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseSqlServer(TestDatabase.CreateConnectionString("ColorMigration")));
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        try
        {
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("20261128155120_Billing");
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO [CarCategories] ([NameAr], [NameEn], [Slug], [DepositAmount], [IsDeleted], [CreatedAt])
                VALUES (N'فئة', N'Category', N'category', 0, 0, SYSDATETIMEOFFSET());
                DECLARE @category int = SCOPE_IDENTITY();
                INSERT INTO [Cars] ([PlateNumber], [NormalizedPlate], [Make], [Model], [Year], [Color], [CategoryId], [DailyPrice], [Mileage], [Status], [IsActive], [IsDeleted], [CreatedAt])
                VALUES
                    (N'P1', N'P1', N'Make', N'M1', 2024, N' white ', @category, 100, 0, N'Available', 1, 0, SYSDATETIMEOFFSET()),
                    (N'P2', N'P2', N'Make', N'M2', 2024, N'أسود', @category, 100, 0, N'Available', 1, 0, SYSDATETIMEOFFSET()),
                    (N'P3', N'P3', N'Make', N'M3', 2024, N'Grey', @category, 100, 0, N'Available', 1, 0, SYSDATETIMEOFFSET()),
                    (N'P4', N'P4', N'Make', N'M4', 2024, N'فضي', @category, 100, 0, N'Available', 1, 1, SYSDATETIMEOFFSET()),
                    (N'P5', N'P5', N'Make', N'M5', 2024, N'Pearl white', @category, 100, 0, N'Available', 1, 0, SYSDATETIMEOFFSET()),
                    (N'P6', N'P6', N'Make', N'M6', 2024, N'', @category, 100, 0, N'Available', 1, 0, SYSDATETIMEOFFSET()),
                    (N'P7', N'P7', N'Make', N'M7', 2024, NULL, @category, 100, 0, N'Available', 1, 0, SYSDATETIMEOFFSET());
                """);

            await migrator.MigrateAsync();

            var colors = await db.Cars.IgnoreQueryFilters().OrderBy(c => c.PlateNumber).Select(c => c.Color).ToListAsync();
            Assert.Equal(new CarColor?[] { CarColor.White, CarColor.Black, CarColor.Gray, CarColor.Silver, CarColor.Other, null, null }, colors);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
