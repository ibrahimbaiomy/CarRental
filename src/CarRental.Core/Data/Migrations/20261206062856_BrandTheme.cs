using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class BrandTheme : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BrandTheme",
                table: "RentalSettings",
                type: "varchar(20)",
                unicode: false,
                maxLength: 20,
                nullable: false,
                defaultValue: "Teal");

            migrationBuilder.UpdateData(
                table: "RentalSettings",
                keyColumn: "Id",
                keyValue: 1,
                column: "BrandTheme",
                value: "Teal");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BrandTheme",
                table: "RentalSettings");
        }
    }
}
