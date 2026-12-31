using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EnrollmentCancellation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "cancel_reason",
                table: "enrollments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "cancelled_at",
                table: "enrollments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cancelled_by_id",
                table: "enrollments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_enrollments_cancelled_by_id",
                table: "enrollments",
                column: "cancelled_by_id");

            migrationBuilder.AddForeignKey(
                name: "fk_enrollments_users_cancelled_by_id",
                table: "enrollments",
                column: "cancelled_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Registrations whose application was cancelled before this was recorded: cancelled with it, by the same
            // person, for the same reason. Written by hand: keep it when the migration is generated again.
            migrationBuilder.Sql("""
                UPDATE enrollments e
                SET cancelled_at = a.stage_changed_at,
                    cancel_reason = left(coalesce(nullif(btrim(a.cancel_reason), ''), 'Application cancelled'), 500),
                    cancelled_by_id = (
                        SELECT h.by_id
                        FROM application_stage_changes h
                        JOIN users u ON u.id = h.by_id
                        WHERE h.application_id = a.id AND h."to" = 'Cancelled'
                        ORDER BY h.at DESC
                        LIMIT 1)
                FROM applications a
                WHERE a.enrollment_id = e.id AND a.stage = 'Cancelled';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_enrollments_users_cancelled_by_id",
                table: "enrollments");

            migrationBuilder.DropIndex(
                name: "ix_enrollments_cancelled_by_id",
                table: "enrollments");

            migrationBuilder.DropColumn(
                name: "cancel_reason",
                table: "enrollments");

            migrationBuilder.DropColumn(
                name: "cancelled_at",
                table: "enrollments");

            migrationBuilder.DropColumn(
                name: "cancelled_by_id",
                table: "enrollments");
        }
    }
}
