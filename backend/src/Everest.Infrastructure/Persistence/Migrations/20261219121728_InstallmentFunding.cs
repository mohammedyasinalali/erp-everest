using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InstallmentFunding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "installment_fundings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    installment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    enrollment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    student_share = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    cashback = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    advance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    advance_due_on = table.Column<DateOnly>(type: "date", nullable: true),
                    advance_obligation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    responsible_id = table.Column<Guid>(type: "uuid", nullable: true),
                    guarantors = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    agreement_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    alerted_on = table.Column<DateOnly>(type: "date", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_installment_fundings", x => x.id);
                    table.CheckConstraint("ck_installment_fundings_advance_due", "advance = 0 OR advance_due_on IS NOT NULL");
                    table.CheckConstraint("ck_installment_fundings_parts", "student_share >= 0 AND cashback >= 0 AND advance >= 0");
                    table.ForeignKey(
                        name: "fk_installment_fundings_enrollments_enrollment_id",
                        column: x => x.enrollment_id,
                        principalTable: "enrollments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_installment_fundings_installments_installment_id",
                        column: x => x.installment_id,
                        principalTable: "installments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_installment_fundings_obligations_advance_obligation_id",
                        column: x => x.advance_obligation_id,
                        principalTable: "obligations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_installment_fundings_stored_files_agreement_file_id",
                        column: x => x.agreement_file_id,
                        principalTable: "stored_files",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_installment_fundings_students_student_id",
                        column: x => x.student_id,
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_installment_fundings_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_installment_fundings_users_responsible_id",
                        column: x => x.responsible_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_installment_fundings_advance_obligation_id",
                table: "installment_fundings",
                column: "advance_obligation_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_installment_fundings_agreement_file_id",
                table: "installment_fundings",
                column: "agreement_file_id");

            migrationBuilder.CreateIndex(
                name: "ix_installment_fundings_created_by_id",
                table: "installment_fundings",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_installment_fundings_enrollment_id",
                table: "installment_fundings",
                column: "enrollment_id");

            migrationBuilder.CreateIndex(
                name: "ix_installment_fundings_installment_id",
                table: "installment_fundings",
                column: "installment_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_installment_fundings_responsible_id",
                table: "installment_fundings",
                column: "responsible_id");

            migrationBuilder.CreateIndex(
                name: "ix_installment_fundings_student_id",
                table: "installment_fundings",
                column: "student_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "installment_fundings");
        }
    }
}
