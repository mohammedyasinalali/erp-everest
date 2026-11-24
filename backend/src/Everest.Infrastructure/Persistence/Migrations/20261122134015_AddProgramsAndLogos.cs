using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProgramsAndLogos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "logo_file_id",
                table: "universities",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "logo_file_id",
                table: "agents",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "programs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    university_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    faculty = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    degree = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    language = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    language_note = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    annual_fee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    advance_payment_fee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    prep_school_fee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    deposit = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    fees_note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    thesis = table.Column<bool>(type: "boolean", nullable: true),
                    distance = table.Column<bool>(type: "boolean", nullable: false),
                    evening = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    duration_years = table.Column<decimal>(type: "numeric(3,1)", precision: 3, scale: 1, nullable: true),
                    academic_year = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_programs", x => x.id);
                    table.CheckConstraint("ck_programs_advance", "advance_payment_fee IS NULL OR advance_payment_fee <= annual_fee");
                    table.CheckConstraint("ck_programs_annual_fee", "annual_fee > 0");
                    table.CheckConstraint("ck_programs_thesis", "thesis IS NULL OR degree = 'Master'");
                    table.ForeignKey(
                        name: "fk_programs_universities_university_id",
                        column: x => x.university_id,
                        principalTable: "universities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_universities_logo_file_id",
                table: "universities",
                column: "logo_file_id");

            migrationBuilder.CreateIndex(
                name: "ix_agents_logo_file_id",
                table: "agents",
                column: "logo_file_id");

            migrationBuilder.CreateIndex(
                name: "ix_programs_degree",
                table: "programs",
                column: "degree");

            migrationBuilder.CreateIndex(
                name: "ix_programs_language",
                table: "programs",
                column: "language");

            migrationBuilder.CreateIndex(
                name: "ix_programs_status",
                table: "programs",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_programs_university_id",
                table: "programs",
                column: "university_id");

            migrationBuilder.AddForeignKey(
                name: "fk_agents_stored_files_logo_file_id",
                table: "agents",
                column: "logo_file_id",
                principalTable: "stored_files",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_universities_stored_files_logo_file_id",
                table: "universities",
                column: "logo_file_id",
                principalTable: "stored_files",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // The same program can't be listed twice: case-insensitive name, and thesis null/false/true.
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ux_programs_identity ON programs " +
                "(university_id, lower(name), degree, language, coalesce(thesis::int, -1), distance, evening);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_programs_identity;");

            migrationBuilder.DropForeignKey(
                name: "fk_agents_stored_files_logo_file_id",
                table: "agents");

            migrationBuilder.DropForeignKey(
                name: "fk_universities_stored_files_logo_file_id",
                table: "universities");

            migrationBuilder.DropTable(
                name: "programs");

            migrationBuilder.DropIndex(
                name: "ix_universities_logo_file_id",
                table: "universities");

            migrationBuilder.DropIndex(
                name: "ix_agents_logo_file_id",
                table: "agents");

            migrationBuilder.DropColumn(
                name: "logo_file_id",
                table: "universities");

            migrationBuilder.DropColumn(
                name: "logo_file_id",
                table: "agents");
        }
    }
}
