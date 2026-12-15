using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Budgets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "cost_centre_id",
                table: "obligations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "enrollment_id",
                table: "obligations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "spending_class",
                table: "obligations",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cost_centre_id",
                table: "cash_movements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "enrollment_id",
                table: "cash_movements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "spending_class",
                table: "cash_movements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "cost_centres",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    department = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    allocation_base = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cost_centres", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "budget_overruns",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    cost_centre_id = table.Column<Guid>(type: "uuid", nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    requested_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_budget_overruns", x => x.id);
                    table.CheckConstraint("ck_budget_overruns_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_budget_overruns_cost_centres_cost_centre_id",
                        column: x => x.cost_centre_id,
                        principalTable: "cost_centres",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_budget_overruns_users_decided_by_id",
                        column: x => x.decided_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_budget_overruns_users_requested_by_id",
                        column: x => x.requested_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "budgets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    cost_centre_id = table.Column<Guid>(type: "uuid", nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    proposed_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    proposed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reject_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_budgets", x => x.id);
                    table.CheckConstraint("ck_budgets_amount", "amount >= 0");
                    table.ForeignKey(
                        name: "fk_budgets_cost_centres_cost_centre_id",
                        column: x => x.cost_centre_id,
                        principalTable: "cost_centres",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_budgets_users_decided_by_id",
                        column: x => x.decided_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_budgets_users_proposed_by_id",
                        column: x => x.proposed_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "cost_centres",
                columns: new[] { "id", "allocation_base", "code", "created_at", "department", "is_active", "name", "updated_at" },
                values: new object[,]
                {
                    { new Guid("0193c1a0-0000-7000-8000-000000000001"), "AllRegistrations", "GEN", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, true, "General", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { new Guid("0193c1a0-0000-7000-8000-000000000002"), "NotAllocated", "MGT", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Management", true, "Management", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { new Guid("0193c1a0-0000-7000-8000-000000000003"), "NotAllocated", "AGT", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Agents", true, "Agents", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { new Guid("0193c1a0-0000-7000-8000-000000000004"), "NotAllocated", "ADM", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Admissions", true, "Admissions", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { new Guid("0193c1a0-0000-7000-8000-000000000005"), "NotAllocated", "DOC", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Documents", true, "Documents", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { new Guid("0193c1a0-0000-7000-8000-000000000006"), "NotAllocated", "HR", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "HumanResources", true, "Human resources", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { new Guid("0193c1a0-0000-7000-8000-000000000007"), "NotAllocated", "FIN", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Finance", true, "Finance", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { new Guid("0193c1a0-0000-7000-8000-000000000008"), "NotAllocated", "SAL", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Sales", true, "Sales", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { new Guid("0193c1a0-0000-7000-8000-000000000009"), "NotAllocated", "MKT", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "Marketing", true, "Marketing", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) },
                    { new Guid("0193c1a0-0000-7000-8000-00000000000a"), "NotAllocated", "IT", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "IT", true, "IT", new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)) }
                });

            migrationBuilder.CreateIndex(
                name: "ix_obligations_cost_centre_id_opened_on",
                table: "obligations",
                columns: new[] { "cost_centre_id", "opened_on" });

            migrationBuilder.CreateIndex(
                name: "ix_obligations_enrollment_id",
                table: "obligations",
                column: "enrollment_id");

            migrationBuilder.CreateIndex(
                name: "ix_cash_movements_cost_centre_id_operation_on",
                table: "cash_movements",
                columns: new[] { "cost_centre_id", "operation_on" });

            migrationBuilder.CreateIndex(
                name: "ix_cash_movements_enrollment_id",
                table: "cash_movements",
                column: "enrollment_id");

            migrationBuilder.CreateIndex(
                name: "ix_budget_overruns_cost_centre_id",
                table: "budget_overruns",
                column: "cost_centre_id");

            migrationBuilder.CreateIndex(
                name: "ix_budget_overruns_decided_by_id",
                table: "budget_overruns",
                column: "decided_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_budget_overruns_month_cost_centre_id_currency",
                table: "budget_overruns",
                columns: new[] { "month", "cost_centre_id", "currency" });

            migrationBuilder.CreateIndex(
                name: "ix_budget_overruns_requested_by_id",
                table: "budget_overruns",
                column: "requested_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_budgets_cost_centre_id_month_currency",
                table: "budgets",
                columns: new[] { "cost_centre_id", "month", "currency" },
                unique: true,
                filter: "status = 'Proposed'");

            migrationBuilder.CreateIndex(
                name: "ix_budgets_decided_by_id",
                table: "budgets",
                column: "decided_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_budgets_month_cost_centre_id_currency",
                table: "budgets",
                columns: new[] { "month", "cost_centre_id", "currency" });

            migrationBuilder.CreateIndex(
                name: "ix_budgets_proposed_by_id",
                table: "budgets",
                column: "proposed_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_cost_centres_code",
                table: "cost_centres",
                column: "code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_cash_movements_cost_centres_cost_centre_id",
                table: "cash_movements",
                column: "cost_centre_id",
                principalTable: "cost_centres",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_cash_movements_enrollments_enrollment_id",
                table: "cash_movements",
                column: "enrollment_id",
                principalTable: "enrollments",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_obligations_cost_centres_cost_centre_id",
                table: "obligations",
                column: "cost_centre_id",
                principalTable: "cost_centres",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_obligations_enrollments_enrollment_id",
                table: "obligations",
                column: "enrollment_id",
                principalTable: "enrollments",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_cash_movements_cost_centres_cost_centre_id",
                table: "cash_movements");

            migrationBuilder.DropForeignKey(
                name: "fk_cash_movements_enrollments_enrollment_id",
                table: "cash_movements");

            migrationBuilder.DropForeignKey(
                name: "fk_obligations_cost_centres_cost_centre_id",
                table: "obligations");

            migrationBuilder.DropForeignKey(
                name: "fk_obligations_enrollments_enrollment_id",
                table: "obligations");

            migrationBuilder.DropTable(
                name: "budget_overruns");

            migrationBuilder.DropTable(
                name: "budgets");

            migrationBuilder.DropTable(
                name: "cost_centres");

            migrationBuilder.DropIndex(
                name: "ix_obligations_cost_centre_id_opened_on",
                table: "obligations");

            migrationBuilder.DropIndex(
                name: "ix_obligations_enrollment_id",
                table: "obligations");

            migrationBuilder.DropIndex(
                name: "ix_cash_movements_cost_centre_id_operation_on",
                table: "cash_movements");

            migrationBuilder.DropIndex(
                name: "ix_cash_movements_enrollment_id",
                table: "cash_movements");

            migrationBuilder.DropColumn(
                name: "cost_centre_id",
                table: "obligations");

            migrationBuilder.DropColumn(
                name: "enrollment_id",
                table: "obligations");

            migrationBuilder.DropColumn(
                name: "spending_class",
                table: "obligations");

            migrationBuilder.DropColumn(
                name: "cost_centre_id",
                table: "cash_movements");

            migrationBuilder.DropColumn(
                name: "enrollment_id",
                table: "cash_movements");

            migrationBuilder.DropColumn(
                name: "spending_class",
                table: "cash_movements");
        }
    }
}
