using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Core.Data.Migrations
{
    /// <summary>
    /// D63: the six brand themes become three, default Asphalt. Settings never saved (a new deployment still on
    /// the seeded Teal) take the new default; a saved theme moves to the nearest new one (Teal, Emerald and
    /// Burgundy to Sinai; Navy and Royal blue to Egyptian blue; Charcoal and amber to Asphalt). Down maps each
    /// back to the theme it mostly came from.
    /// </summary>
    public partial class ThreeBrandThemes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE RentalSettings SET BrandTheme = CASE
                    WHEN UpdatedAt IS NULL AND BrandTheme = 'Teal' THEN 'Asphalt'
                    WHEN BrandTheme IN ('Navy', 'RoyalBlue', 'EgyptianBlue') THEN 'EgyptianBlue'
                    WHEN BrandTheme IN ('CharcoalAmber', 'Asphalt') THEN 'Asphalt'
                    ELSE 'Sinai' END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE RentalSettings SET BrandTheme = CASE BrandTheme
                    WHEN 'EgyptianBlue' THEN 'Navy'
                    WHEN 'Asphalt' THEN 'CharcoalAmber'
                    ELSE 'Teal' END;
                """);
        }
    }
}
