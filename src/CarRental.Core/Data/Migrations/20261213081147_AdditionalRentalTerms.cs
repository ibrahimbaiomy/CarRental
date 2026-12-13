using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AdditionalRentalTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "RentalTermsEn",
                table: "RentalSettings",
                newName: "AdditionalTermsEn");

            migrationBuilder.RenameColumn(
                name: "RentalTermsAr",
                table: "RentalSettings",
                newName: "AdditionalTermsAr");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "AdditionalTermsEn",
                table: "RentalSettings",
                newName: "RentalTermsEn");

            migrationBuilder.RenameColumn(
                name: "AdditionalTermsAr",
                table: "RentalSettings",
                newName: "RentalTermsAr");
        }
    }
}
