using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Attendance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "attendance_days",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    shift_starts_at = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    shift_ends_at = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    shift_break_minutes = table.Column<int>(type: "integer", nullable: false),
                    checked_in_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    checked_out_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    break_minutes = table.Column<int>(type: "integer", nullable: false),
                    break_started_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    entered_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attendance_days", x => x.id);
                    table.CheckConstraint("ck_attendance_days_by_hand", "entered_by_id IS NULL OR note IS NOT NULL");
                    table.CheckConstraint("ck_attendance_days_shift", "(shift_starts_at IS NULL) = (shift_ends_at IS NULL)");
                    table.CheckConstraint("ck_attendance_days_times", "checked_out_at IS NULL OR checked_out_at >= checked_in_at");
                    table.ForeignKey(
                        name: "fk_attendance_days_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_attendance_days_users_entered_by_id",
                        column: x => x.entered_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "attendance_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    matter = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    excuse = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    checked_in_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    checked_out_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    break_minutes = table.Column<int>(type: "integer", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    decided_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attendance_requests", x => x.id);
                    table.CheckConstraint("ck_attendance_requests_correction", "(matter = 'Correction') = (checked_in_at IS NOT NULL)");
                    table.CheckConstraint("ck_attendance_requests_decision", "(status = 'Pending') = (decided_by_id IS NULL) AND (status = 'Pending') = (decided_at IS NULL)");
                    table.ForeignKey(
                        name: "fk_attendance_requests_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_attendance_requests_users_decided_by_id",
                        column: x => x.decided_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "work_schedules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    days = table.Column<string>(type: "jsonb", nullable: false),
                    break_minutes = table.Column<int>(type: "integer", nullable: false),
                    set_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_schedules", x => x.id);
                    table.CheckConstraint("ck_work_schedules_break", "break_minutes BETWEEN 0 AND 240");
                    table.ForeignKey(
                        name: "fk_work_schedules_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_schedules_users_set_by_id",
                        column: x => x.set_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_attendance_days_employee_id_day",
                table: "attendance_days",
                columns: new[] { "employee_id", "day" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_attendance_days_entered_by_id",
                table: "attendance_days",
                column: "entered_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_attendance_requests_decided_by_id",
                table: "attendance_requests",
                column: "decided_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_attendance_requests_employee_id_day_matter",
                table: "attendance_requests",
                columns: new[] { "employee_id", "day", "matter" },
                unique: true,
                filter: "matter <> 'Correction' OR status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ix_work_schedules_employee_id_effective_from",
                table: "work_schedules",
                columns: new[] { "employee_id", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_schedules_set_by_id",
                table: "work_schedules",
                column: "set_by_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "attendance_days");

            migrationBuilder.DropTable(
                name: "attendance_requests");

            migrationBuilder.DropTable(
                name: "work_schedules");
        }
    }
}
