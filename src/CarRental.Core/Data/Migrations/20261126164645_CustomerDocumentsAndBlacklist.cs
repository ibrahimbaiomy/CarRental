using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class CustomerDocumentsAndBlacklist : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BlacklistReason",
                table: "Customers",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "BlacklistedAt",
                table: "Customers",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "Attachments",
                type: "varchar(20)",
                unicode: false,
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            // Existing attachments are untyped documents.
            migrationBuilder.Sql("UPDATE [Attachments] SET [Kind] = N'Other' WHERE [Kind] = N'';");

            // D49: national ID and license number are stored normalized (spaces and hyphens removed, upper case)
            // before the unique indexes are created; empty values become NULL.
            migrationBuilder.Sql("UPDATE [Customers] SET [NationalId] = NULLIF(UPPER(REPLACE(REPLACE(LTRIM(RTRIM([NationalId])), N' ', N''), N'-', N'')), N''), [LicenseNumber] = NULLIF(UPPER(REPLACE(REPLACE(LTRIM(RTRIM([LicenseNumber])), N' ', N''), N'-', N'')), N'');");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_LicenseNumber",
                table: "Customers",
                column: "LicenseNumber",
                unique: true,
                filter: "[IsDeleted] = 0 AND [LicenseNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_NationalId",
                table: "Customers",
                column: "NationalId",
                unique: true,
                filter: "[IsDeleted] = 0 AND [NationalId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Customers_LicenseNumber",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_NationalId",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "BlacklistReason",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "BlacklistedAt",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Attachments");
        }
    }
}
