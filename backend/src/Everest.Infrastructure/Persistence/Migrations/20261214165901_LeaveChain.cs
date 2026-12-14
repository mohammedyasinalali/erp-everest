using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LeaveChain : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "deputy_approved_at",
                table: "leave_requests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "deputy_approved_by_id",
                table: "leave_requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "manager_approved_at",
                table: "leave_requests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "manager_approved_by_id",
                table: "leave_requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "step",
                table: "leave_requests",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "manager_id",
                table: "employees",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_leave_requests_deputy_approved_by_id",
                table: "leave_requests",
                column: "deputy_approved_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_requests_manager_approved_by_id",
                table: "leave_requests",
                column: "manager_approved_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_requests_step",
                table: "leave_requests",
                column: "step");

            // Requests already waiting were waiting for management: they continue at the deputy's step.
            migrationBuilder.Sql("UPDATE leave_requests SET step = 'Deputy' WHERE status = 'Pending';");

            migrationBuilder.AddCheckConstraint(
                name: "ck_leave_requests_step",
                table: "leave_requests",
                sql: "(status = 'Pending') = (step IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_employees_manager_id",
                table: "employees",
                column: "manager_id");

            migrationBuilder.AddForeignKey(
                name: "fk_employees_users_manager_id",
                table: "employees",
                column: "manager_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_leave_requests_users_deputy_approved_by_id",
                table: "leave_requests",
                column: "deputy_approved_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_leave_requests_users_manager_approved_by_id",
                table: "leave_requests",
                column: "manager_approved_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_employees_users_manager_id",
                table: "employees");

            migrationBuilder.DropForeignKey(
                name: "fk_leave_requests_users_deputy_approved_by_id",
                table: "leave_requests");

            migrationBuilder.DropForeignKey(
                name: "fk_leave_requests_users_manager_approved_by_id",
                table: "leave_requests");

            migrationBuilder.DropIndex(
                name: "ix_leave_requests_deputy_approved_by_id",
                table: "leave_requests");

            migrationBuilder.DropIndex(
                name: "ix_leave_requests_manager_approved_by_id",
                table: "leave_requests");

            migrationBuilder.DropIndex(
                name: "ix_leave_requests_step",
                table: "leave_requests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_leave_requests_step",
                table: "leave_requests");

            migrationBuilder.DropIndex(
                name: "ix_employees_manager_id",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "deputy_approved_at",
                table: "leave_requests");

            migrationBuilder.DropColumn(
                name: "deputy_approved_by_id",
                table: "leave_requests");

            migrationBuilder.DropColumn(
                name: "manager_approved_at",
                table: "leave_requests");

            migrationBuilder.DropColumn(
                name: "manager_approved_by_id",
                table: "leave_requests");

            migrationBuilder.DropColumn(
                name: "step",
                table: "leave_requests");

            migrationBuilder.DropColumn(
                name: "manager_id",
                table: "employees");
        }
    }
}
