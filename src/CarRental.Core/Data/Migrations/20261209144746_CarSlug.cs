using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarRental.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class CarSlug : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Slug",
                table: "Cars",
                type: "varchar(100)",
                unicode: false,
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            // Existing cars get the same slug a new car would (FleetService.CarSlug): "make-model-year" from the
            // lowercase a-z and digits of make and model, "car-year" when none are left, then "-2", "-3"... among
            // non-deleted cars, oldest car first.
            migrationBuilder.Sql("""
                DECLARE @id int, @make nvarchar(50), @model nvarchar(50), @year int;
                DECLARE @src nvarchar(110), @out varchar(200), @slug varchar(100), @i int, @n int, @code int, @pending bit;
                DECLARE cars CURSOR LOCAL FAST_FORWARD FOR SELECT [Id], [Make], [Model], [Year] FROM [Cars] ORDER BY [Id];
                OPEN cars;
                FETCH NEXT FROM cars INTO @id, @make, @model, @year;
                WHILE @@FETCH_STATUS = 0
                BEGIN
                    SET @src = LOWER(@make + N' ' + @model);
                    SET @out = '';
                    SET @pending = 0;
                    SET @i = 1;
                    WHILE @i <= LEN(@src)
                    BEGIN
                        SET @code = UNICODE(SUBSTRING(@src, @i, 1));
                        IF @code BETWEEN 97 AND 122 OR @code BETWEEN 48 AND 57
                        BEGIN
                            IF @pending = 1 AND LEN(@out) > 0 SET @out = @out + '-';
                            SET @out = @out + CHAR(@code);
                            SET @pending = 0;
                        END
                        ELSE SET @pending = 1;
                        SET @i = @i + 1;
                    END
                    IF LEN(@out) = 0 SET @out = 'car';
                    IF LEN(@out) > 88 SET @out = LEFT(@out, 88);
                    WHILE RIGHT(@out, 1) = '-' SET @out = LEFT(@out, LEN(@out) - 1);
                    SET @out = @out + '-' + CAST(@year AS varchar(4));
                    SET @slug = @out;
                    SET @n = 2;
                    WHILE EXISTS (SELECT 1 FROM [Cars] WHERE [Slug] = @slug AND [IsDeleted] = 0 AND [Id] <> @id)
                    BEGIN
                        SET @slug = @out + '-' + CAST(@n AS varchar(10));
                        SET @n = @n + 1;
                    END
                    UPDATE [Cars] SET [Slug] = @slug WHERE [Id] = @id;
                    FETCH NEXT FROM cars INTO @id, @make, @model, @year;
                END
                CLOSE cars;
                DEALLOCATE cars;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Cars_Slug",
                table: "Cars",
                column: "Slug",
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Cars_Slug",
                table: "Cars");

            migrationBuilder.DropColumn(
                name: "Slug",
                table: "Cars");
        }
    }
}
