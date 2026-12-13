using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StudentApplications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Student codes (STU-000001) and application codes (EVER-000001) come from these;
            // existing students get theirs when the column is added.
            migrationBuilder.Sql("CREATE SEQUENCE student_code_seq;");
            migrationBuilder.Sql("CREATE SEQUENCE application_code_seq;");

            migrationBuilder.AddColumn<DateOnly>(
                name: "birth_date",
                table: "students",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "code",
                table: "students",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValueSql: "'STU-' || lpad(nextval('student_code_seq')::text, 6, '0')");

            migrationBuilder.AddColumn<string>(
                name: "passport_country",
                table: "students",
                type: "character(2)",
                fixedLength: true,
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "passport_key",
                table: "students",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            // Passports already on file: same number written differently is the same passport. Their issuing
            // country is unknown until someone fills it in, so they don't clash with each other yet.
            migrationBuilder.Sql(
                "UPDATE students SET passport_key = upper(regexp_replace(passport_number, '[^[:alnum:]]', '', 'g')) " +
                "WHERE passport_number IS NOT NULL;");

            migrationBuilder.CreateTable(
                name: "applications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValueSql: "'EVER-' || lpad(nextval('application_code_seq')::text, 6, '0')"),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    university_id = table.Column<Guid>(type: "uuid", nullable: false),
                    program_id = table.Column<Guid>(type: "uuid", nullable: false),
                    intake_year = table.Column<int>(type: "integer", nullable: false),
                    intake_term = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    stage_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    stage_note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    offer_expires_on = table.Column<DateOnly>(type: "date", nullable: true),
                    visa_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    visa_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    enrollment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    fee = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    fee_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_applications", x => x.id);
                    table.CheckConstraint("ck_applications_cancel_reason", "stage <> 'Cancelled' OR cancel_reason IS NOT NULL");
                    table.CheckConstraint("ck_applications_registered", "stage NOT IN ('FinalAcceptance', 'Completed') OR enrollment_id IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_applications_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_applications_enrollments_enrollment_id",
                        column: x => x.enrollment_id,
                        principalTable: "enrollments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_applications_programs_program_id",
                        column: x => x.program_id,
                        principalTable: "programs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_applications_students_student_id",
                        column: x => x.student_id,
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_applications_universities_university_id",
                        column: x => x.university_id,
                        principalTable: "universities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "student_files",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_student_files", x => x.id);
                    table.ForeignKey(
                        name: "fk_student_files_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_student_files_stored_files_file_id",
                        column: x => x.file_id,
                        principalTable: "stored_files",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_student_files_students_student_id",
                        column: x => x.student_id,
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_student_files_users_uploaded_by_id",
                        column: x => x.uploaded_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "application_files",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_application_files", x => x.id);
                    table.ForeignKey(
                        name: "fk_application_files_applications_application_id",
                        column: x => x.application_id,
                        principalTable: "applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_application_files_asp_net_users_uploaded_by_id",
                        column: x => x.uploaded_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_application_files_stored_files_file_id",
                        column: x => x.file_id,
                        principalTable: "stored_files",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "application_stage_changes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    to = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    waited = table.Column<TimeSpan>(type: "interval", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_application_stage_changes", x => x.id);
                    table.ForeignKey(
                        name: "fk_application_stage_changes_applications_application_id",
                        column: x => x.application_id,
                        principalTable: "applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_application_stage_changes_asp_net_users_by_id",
                        column: x => x.by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_students_code",
                table: "students",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_students_passport",
                table: "students",
                columns: new[] { "passport_country", "passport_key" },
                unique: true,
                filter: "passport_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_application_files_application_id",
                table: "application_files",
                column: "application_id");

            migrationBuilder.CreateIndex(
                name: "ix_application_files_file_id",
                table: "application_files",
                column: "file_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_application_files_uploaded_by_id",
                table: "application_files",
                column: "uploaded_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_application_stage_changes_application_id_at",
                table: "application_stage_changes",
                columns: new[] { "application_id", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_application_stage_changes_by_id",
                table: "application_stage_changes",
                column: "by_id");

            migrationBuilder.CreateIndex(
                name: "ix_applications_agent_id_stage",
                table: "applications",
                columns: new[] { "agent_id", "stage" });

            migrationBuilder.CreateIndex(
                name: "ix_applications_code",
                table: "applications",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_applications_enrollment_id",
                table: "applications",
                column: "enrollment_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_applications_program_id",
                table: "applications",
                column: "program_id");

            migrationBuilder.CreateIndex(
                name: "ix_applications_stage_stage_changed_at",
                table: "applications",
                columns: new[] { "stage", "stage_changed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_applications_university_id",
                table: "applications",
                column: "university_id");

            migrationBuilder.CreateIndex(
                name: "ux_applications_one_open_per_university",
                table: "applications",
                columns: new[] { "student_id", "university_id" },
                unique: true,
                filter: "stage IN ('Submitted', 'MissingPapers', 'PreliminaryAcceptance', 'PaymentUnderReview')");

            migrationBuilder.CreateIndex(
                name: "ix_student_files_agent_id",
                table: "student_files",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_student_files_file_id",
                table: "student_files",
                column: "file_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_student_files_student_id",
                table: "student_files",
                column: "student_id");

            migrationBuilder.CreateIndex(
                name: "ix_student_files_uploaded_by_id",
                table: "student_files",
                column: "uploaded_by_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "application_files");

            migrationBuilder.DropTable(
                name: "application_stage_changes");

            migrationBuilder.DropTable(
                name: "student_files");

            migrationBuilder.DropTable(
                name: "applications");

            migrationBuilder.DropIndex(
                name: "ix_students_code",
                table: "students");

            migrationBuilder.DropIndex(
                name: "ux_students_passport",
                table: "students");

            migrationBuilder.DropColumn(
                name: "birth_date",
                table: "students");

            migrationBuilder.DropColumn(
                name: "code",
                table: "students");

            migrationBuilder.DropColumn(
                name: "passport_country",
                table: "students");

            migrationBuilder.DropColumn(
                name: "passport_key",
                table: "students");

            migrationBuilder.Sql("DROP SEQUENCE application_code_seq;");
            migrationBuilder.Sql("DROP SEQUENCE student_code_seq;");
        }
    }
}
