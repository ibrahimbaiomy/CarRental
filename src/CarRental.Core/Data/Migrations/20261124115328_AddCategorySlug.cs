using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCategorySlug : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Slug",
                table: "CarCategories",
                type: "varchar(100)",
                unicode: false,
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            // Existing categories get a unique placeholder slug the admin can edit (D48).
            migrationBuilder.Sql("UPDATE [CarCategories] SET [Slug] = CONCAT('category-', [Id]) WHERE [Slug] = '';");

            migrationBuilder.CreateIndex(
                name: "IX_CarCategories_Slug",
                table: "CarCategories",
                column: "Slug",
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CarCategories_Slug",
                table: "CarCategories");

            migrationBuilder.DropColumn(
                name: "Slug",
                table: "CarCategories");
        }
    }
}
