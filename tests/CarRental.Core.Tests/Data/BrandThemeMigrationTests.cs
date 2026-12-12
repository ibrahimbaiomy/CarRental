using CarRental.Core.Data;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Data;

// D63: the ThreeBrandThemes migration moves the six old themes to the nearest of the three; settings never saved
// (a new deployment on the seeded Teal) take the new default, Asphalt.
public class BrandThemeMigrationTests
{
    private const string Before = "20261209144746_CarSlug";

    [Fact]
    public async Task Old_themes_move_to_the_nearest_new_one_and_unsaved_settings_take_the_default()
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseSqlServer(TestDatabase.CreateConnectionString("ThemeMigration")));
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var migrator = db.GetService<IMigrator>();
        try
        {
            var cases = new (string Old, bool Saved, BrandTheme Expected)[]
            {
                ("Teal", false, BrandTheme.Asphalt),
                ("Teal", true, BrandTheme.Sinai),
                ("Emerald", true, BrandTheme.Sinai),
                ("Burgundy", true, BrandTheme.Sinai),
                ("Navy", true, BrandTheme.EgyptianBlue),
                ("RoyalBlue", true, BrandTheme.EgyptianBlue),
                ("CharcoalAmber", true, BrandTheme.Asphalt),
            };

            foreach (var (old, saved, expected) in cases)
            {
                await migrator.MigrateAsync(Before);
                await db.Database.ExecuteSqlRawAsync(
                    "UPDATE RentalSettings SET BrandTheme = {0}, UpdatedAt = CASE WHEN {1} = 1 THEN SYSDATETIMEOFFSET() ELSE NULL END",
                    old, saved ? 1 : 0);

                await migrator.MigrateAsync();

                var theme = await db.RentalSettings.AsNoTracking().Select(s => s.BrandTheme).SingleAsync();
                Assert.True(expected == theme, $"{old} (saved: {saved}) became {theme}, expected {expected}");
            }
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
