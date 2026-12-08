using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class ArabicSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SearchSubject",
                table: "Notifications",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SearchCustomerName",
                table: "Invoices",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SearchLocation",
                table: "Incidents",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SearchName",
                table: "Customers",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                table: "Cars",
                type: "nvarchar(101)",
                maxLength: 101,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SearchName",
                table: "AspNetUsers",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            // D68: fill the search keys of existing rows with the same rules as ArabicSearch.Normalize.
            migrationBuilder.Sql($"UPDATE Customers SET SearchName = {CarRental.Core.Common.ArabicSearch.SqlExpression("FullName")}");
            migrationBuilder.Sql($"UPDATE AspNetUsers SET SearchName = {CarRental.Core.Common.ArabicSearch.SqlExpression("FullName")}");
            migrationBuilder.Sql($"UPDATE Invoices SET SearchCustomerName = {CarRental.Core.Common.ArabicSearch.SqlExpression("CustomerName")}");
            migrationBuilder.Sql($"UPDATE Incidents SET SearchLocation = {CarRental.Core.Common.ArabicSearch.SqlExpression("ISNULL(Location, N'')")}");
            migrationBuilder.Sql($"UPDATE Cars SET SearchText = {CarRental.Core.Common.ArabicSearch.SqlExpression("Make + N' ' + Model")}");
            migrationBuilder.Sql($"UPDATE Notifications SET SearchSubject = {CarRental.Core.Common.ArabicSearch.SqlExpression("Subject")}");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SearchSubject",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "SearchCustomerName",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "SearchLocation",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "SearchName",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "SearchText",
                table: "Cars");

            migrationBuilder.DropColumn(
                name: "SearchName",
                table: "AspNetUsers");
        }
    }
}
