using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StudentFirstAndLastName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "first_name",
                table: "students",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "last_name",
                table: "students",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            // The names on file came in one piece: the last word is the surname, with the particle before it
            // (as PersonName splits them). The full name stays as it was.
            migrationBuilder.Sql("""
                UPDATE students SET first_name = full_name;
                UPDATE students SET
                    first_name = (regexp_match(full_name, '^(.*?\S)\s+((?:(?:al|el|abu|abou|bin|ben|ibn|abd|abdul|آل|ال|أبو|ابو|بن|ابن|عبد)\s+)*\S+)$', 'i'))[1],
                    last_name = (regexp_match(full_name, '^(.*?\S)\s+((?:(?:al|el|abu|abou|bin|ben|ibn|abd|abdul|آل|ال|أبو|ابو|بن|ابن|عبد)\s+)*\S+)$', 'i'))[2]
                WHERE full_name ~ '\S\s+\S';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "first_name",
                table: "students");

            migrationBuilder.DropColumn(
                name: "last_name",
                table: "students");
        }
    }
}
