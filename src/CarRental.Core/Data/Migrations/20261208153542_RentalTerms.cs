using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class RentalTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RentalTermsAr",
                table: "RentalSettings",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RentalTermsEn",
                table: "RentalSettings",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.UpdateData(
                table: "RentalSettings",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "RentalTermsAr", "RentalTermsEn" },
                values: new object[] { null, null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RentalTermsAr",
                table: "RentalSettings");

            migrationBuilder.DropColumn(
                name: "RentalTermsEn",
                table: "RentalSettings");
        }
    }
}
