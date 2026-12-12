using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class HeroImage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "HeroImagePath",
                table: "RentalSettings",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Height",
                table: "CarImages",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Width",
                table: "CarImages",
                type: "int",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "RentalSettings",
                keyColumn: "Id",
                keyValue: 1,
                column: "HeroImagePath",
                value: null);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HeroImagePath",
                table: "RentalSettings");

            migrationBuilder.DropColumn(
                name: "Height",
                table: "CarImages");

            migrationBuilder.DropColumn(
                name: "Width",
                table: "CarImages");
        }
    }
}
