using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NetAssets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_pay_contracts_terms",
                table: "pay_contracts");

            migrationBuilder.AddColumn<string>(
                name: "calculation",
                table: "pay_items",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "guarantee",
                table: "pay_contracts",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "monthly_drawing",
                table: "pay_contracts",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "share_basis",
                table: "pay_contracts",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "share_percent",
                table: "pay_contracts",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "company_assets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    place = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    responsible_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purchased_on = table.Column<DateOnly>(type: "date", nullable: false),
                    cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    legacy_ref = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    removed_on = table.Column<DateOnly>(type: "date", nullable: true),
                    remove_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_company_assets", x => x.id);
                    table.CheckConstraint("ck_company_assets_amounts", "cost >= 0 AND value >= 0");
                    table.ForeignKey(
                        name: "fk_company_assets_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_company_assets_users_responsible_id",
                        column: x => x.responsible_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "founder_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    @out = table.Column<bool>(name: "out", type: "boolean", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    on = table.Column<DateOnly>(type: "date", nullable: false),
                    legacy_ref = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    movement_id = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    recorded_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_founder_entries", x => x.id);
                    table.CheckConstraint("ck_founder_entries_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_founder_entries_cash_movements_movement_id",
                        column: x => x.movement_id,
                        principalTable: "cash_movements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_founder_entries_users_recorded_by_id",
                        column: x => x.recorded_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_pay_contracts_terms",
                table: "pay_contracts",
                sql: "monthly_amount >= 0 AND (monthly_amount > 0 OR share_percent IS NOT NULL) AND monthly_drawing >= 0 AND (share_percent IS NOT NULL OR (monthly_drawing = 0 AND guarantee IS NULL)) AND pay_delay_days BETWEEN 1 AND 15");

            migrationBuilder.CreateIndex(
                name: "ix_company_assets_created_by_id",
                table: "company_assets",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_company_assets_legacy_ref",
                table: "company_assets",
                column: "legacy_ref",
                unique: true,
                filter: "legacy_ref IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_company_assets_responsible_id",
                table: "company_assets",
                column: "responsible_id");

            migrationBuilder.CreateIndex(
                name: "ix_founder_entries_legacy_ref",
                table: "founder_entries",
                column: "legacy_ref",
                unique: true,
                filter: "legacy_ref IS NOT NULL AND cancelled_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_founder_entries_movement_id",
                table: "founder_entries",
                column: "movement_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_founder_entries_recorded_by_id",
                table: "founder_entries",
                column: "recorded_by_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "company_assets");

            migrationBuilder.DropTable(
                name: "founder_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pay_contracts_terms",
                table: "pay_contracts");

            migrationBuilder.DropColumn(
                name: "calculation",
                table: "pay_items");

            migrationBuilder.DropColumn(
                name: "guarantee",
                table: "pay_contracts");

            migrationBuilder.DropColumn(
                name: "monthly_drawing",
                table: "pay_contracts");

            migrationBuilder.DropColumn(
                name: "share_basis",
                table: "pay_contracts");

            migrationBuilder.DropColumn(
                name: "share_percent",
                table: "pay_contracts");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pay_contracts_terms",
                table: "pay_contracts",
                sql: "monthly_amount > 0 AND pay_delay_days BETWEEN 1 AND 15");
        }
    }
}
