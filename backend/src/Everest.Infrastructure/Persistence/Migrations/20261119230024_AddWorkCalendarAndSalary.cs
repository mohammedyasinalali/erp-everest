using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkCalendarAndSalary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "salary_amount",
                table: "employees",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "salary_currency",
                table: "employees",
                type: "character varying(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "public_holidays",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_public_holidays", x => x.id);
                    table.CheckConstraint("ck_public_holidays_dates", "ends_on >= starts_on");
                });

            migrationBuilder.CreateTable(
                name: "work_week",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    weekend_days = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_week", x => x.id);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_employees_salary",
                table: "employees",
                sql: "(salary_amount IS NULL) = (salary_currency IS NULL) AND (salary_amount IS NULL OR salary_amount > 0)");

            migrationBuilder.CreateIndex(
                name: "ix_public_holidays_starts_on",
                table: "public_holidays",
                column: "starts_on");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "public_holidays");

            migrationBuilder.DropTable(
                name: "work_week");

            migrationBuilder.DropCheckConstraint(
                name: "ck_employees_salary",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "salary_amount",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "salary_currency",
                table: "employees");
        }
    }
}
