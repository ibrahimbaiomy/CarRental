using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class CarColorList : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Free-text colors (English or Arabic, any case) become CarColor names; anything else becomes Other,
            // an empty value becomes NULL. Soft-deleted cars too.
            migrationBuilder.Sql("""
                UPDATE [Cars] SET [Color] = CASE LOWER(LTRIM(RTRIM([Color])))
                    WHEN N'' THEN NULL
                    WHEN N'white' THEN N'White' WHEN N'أبيض' THEN N'White' WHEN N'ابيض' THEN N'White'
                    WHEN N'black' THEN N'Black' WHEN N'أسود' THEN N'Black' WHEN N'اسود' THEN N'Black'
                    WHEN N'silver' THEN N'Silver' WHEN N'فضي' THEN N'Silver' WHEN N'فضى' THEN N'Silver'
                    WHEN N'gray' THEN N'Gray' WHEN N'grey' THEN N'Gray' WHEN N'رمادي' THEN N'Gray' WHEN N'رمادى' THEN N'Gray'
                    WHEN N'red' THEN N'Red' WHEN N'أحمر' THEN N'Red' WHEN N'احمر' THEN N'Red'
                    WHEN N'blue' THEN N'Blue' WHEN N'أزرق' THEN N'Blue' WHEN N'ازرق' THEN N'Blue'
                    WHEN N'green' THEN N'Green' WHEN N'أخضر' THEN N'Green' WHEN N'اخضر' THEN N'Green'
                    WHEN N'beige' THEN N'Beige' WHEN N'بيج' THEN N'Beige'
                    WHEN N'brown' THEN N'Brown' WHEN N'بني' THEN N'Brown' WHEN N'بنى' THEN N'Brown'
                    ELSE N'Other' END
                WHERE [Color] IS NOT NULL;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Color",
                table: "Cars",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(30)",
                oldMaxLength: 30,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Color",
                table: "Cars",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldNullable: true);
        }
    }
}
