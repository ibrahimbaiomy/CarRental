using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AppSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Key = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    Value = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<int>(type: "int", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<int>(type: "int", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedBy = table.Column<int>(type: "int", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RentalSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    GraceMinutes = table.Column<int>(type: "int", nullable: false),
                    LateFeePerHour = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TurnaroundMinutes = table.Column<int>(type: "int", nullable: false),
                    MinRentalHours = table.Column<int>(type: "int", nullable: false),
                    MinLeadTimeMinutes = table.Column<int>(type: "int", nullable: false),
                    PendingExpiryMinutes = table.Column<int>(type: "int", nullable: false),
                    ConfirmedPaymentDueHours = table.Column<int>(type: "int", nullable: false),
                    TimeZoneId = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    FreeCancellationHours = table.Column<int>(type: "int", nullable: false),
                    CancellationFeeMode = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    CancellationFeeValue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CancellationFeeTaxable = table.Column<bool>(type: "bit", nullable: false),
                    TaxPercent = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DriverEnabled = table.Column<bool>(type: "bit", nullable: false),
                    DriverDailyFee = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ConfirmationMode = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    OnlinePaymentTiming = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                    OnlinePaymentAmount = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    AdvancePercent = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    MinRenterAge = table.Column<int>(type: "int", nullable: false),
                    DefaultLanguage = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: false),
                    LanguageSwitcherVisible = table.Column<bool>(type: "bit", nullable: false),
                    CompanyNameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CompanyNameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CompanyPhone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    CompanyEmail = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    CompanyAddress = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    TaxRegistrationNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    LogoPath = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<int>(type: "int", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedBy = table.Column<int>(type: "int", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedBy = table.Column<int>(type: "int", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RentalSettings", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "RentalSettings",
                columns: new[] { "Id", "AdvancePercent", "CancellationFeeMode", "CancellationFeeTaxable", "CancellationFeeValue", "CompanyAddress", "CompanyEmail", "CompanyNameAr", "CompanyNameEn", "CompanyPhone", "ConfirmationMode", "ConfirmedPaymentDueHours", "CreatedAt", "CreatedBy", "DefaultLanguage", "DeletedAt", "DeletedBy", "DriverDailyFee", "DriverEnabled", "FreeCancellationHours", "GraceMinutes", "IsDeleted", "LanguageSwitcherVisible", "LateFeePerHour", "LogoPath", "MinLeadTimeMinutes", "MinRentalHours", "MinRenterAge", "OnlinePaymentAmount", "OnlinePaymentTiming", "PendingExpiryMinutes", "TaxPercent", "TaxRegistrationNumber", "TimeZoneId", "TurnaroundMinutes", "UpdatedAt", "UpdatedBy" },
                values: new object[] { 1, 0m, "Percent", true, 0m, null, null, null, null, null, "Manual", 24, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "ar", null, null, 0m, false, 24, 60, false, true, 0m, null, 120, 24, 21, "Total", "None", 30, 0m, null, "Africa/Cairo", 60, null, null });

            migrationBuilder.CreateIndex(
                name: "IX_AppSettings_Key",
                table: "AppSettings",
                column: "Key",
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppSettings");

            migrationBuilder.DropTable(
                name: "RentalSettings");
        }
    }
}
