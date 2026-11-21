using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStudentManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_installments_enrollment_id_number",
                table: "installments");

            migrationBuilder.CreateIndex(
                name: "ix_installments_enrollment_id",
                table: "installments",
                column: "enrollment_id");

            // Unique per enrollment, checked at commit: renumbering installments after an edit
            // swaps numbers between rows inside one save.
            migrationBuilder.Sql(
                "ALTER TABLE installments ADD CONSTRAINT ux_installments_enrollment_number " +
                "UNIQUE (enrollment_id, number) DEFERRABLE INITIALLY DEFERRED;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE installments DROP CONSTRAINT ux_installments_enrollment_number;");

            migrationBuilder.DropIndex(
                name: "ix_installments_enrollment_id",
                table: "installments");

            migrationBuilder.CreateIndex(
                name: "ix_installments_enrollment_id_number",
                table: "installments",
                columns: new[] { "enrollment_id", "number" },
                unique: true);
        }
    }
}
