using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LinkCommissionsToTreasury : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "obligation_id",
                table: "commissions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "settled",
                table: "commissions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "movement_id",
                table: "commission_collections",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "reversed_at",
                table: "commission_collections",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "reversed_by_id",
                table: "commission_collections",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_commissions_obligation_id",
                table: "commissions",
                column: "obligation_id",
                unique: true);

            // Commissions paid before the treasury knew them are settled; those owed now each open their debt, so a grant
            // or an advance can be set against them. A commission with nobody to put it under opens at its payout request.
            migrationBuilder.Sql("UPDATE commissions SET settled = amount WHERE status = 'Paid';");
            migrationBuilder.Sql("""
                UPDATE commissions c SET obligation_id = gen_random_uuid()
                WHERE c.status IN ('Due', 'PayoutRequested') AND c.amount > 0
                  AND (COALESCE(c.approved_by_id, c.entered_by_id) IS NOT NULL
                       OR EXISTS (SELECT 1 FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE r.name = 'Admin'));

                INSERT INTO obligations (id, kind, direction, party_kind, party_id, party_name, amount, currency, settled, opened_on, reason,
                                         created_by_id, created_at, updated_at)
                SELECT c.obligation_id, 'Debt', 'OwedByUs', 'Agent', c.agent_id, a.full_name, c.amount, c.amount_currency, 0,
                       (COALESCE(c.approved_at, now()) AT TIME ZONE 'Europe/Istanbul')::date,
                       left('Commission: ' || s.full_name || ' · ' || u.name, 500),
                       COALESCE(c.approved_by_id, c.entered_by_id,
                                (SELECT ur.user_id FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE r.name = 'Admin' ORDER BY ur.user_id LIMIT 1)),
                       now(), now()
                FROM commissions c
                JOIN agents a ON a.id = c.agent_id
                JOIN enrollments e ON e.id = c.enrollment_id
                JOIN students s ON s.id = e.student_id
                JOIN universities u ON u.id = e.university_id
                WHERE c.obligation_id IS NOT NULL;

                UPDATE obligations SET kind = 'Advance'
                WHERE id IN (SELECT advance_obligation_id FROM installment_fundings WHERE advance_obligation_id IS NOT NULL);
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_commissions_settled",
                table: "commissions",
                sql: "settled >= 0 AND settled <= amount");

            migrationBuilder.CreateIndex(
                name: "ix_commission_collections_movement_id",
                table: "commission_collections",
                column: "movement_id");

            migrationBuilder.CreateIndex(
                name: "ix_commission_collections_reversed_by_id",
                table: "commission_collections",
                column: "reversed_by_id");

            migrationBuilder.AddForeignKey(
                name: "fk_commission_collections_cash_movements_movement_id",
                table: "commission_collections",
                column: "movement_id",
                principalTable: "cash_movements",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_commission_collections_users_reversed_by_id",
                table: "commission_collections",
                column: "reversed_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_commissions_obligations_obligation_id",
                table: "commissions",
                column: "obligation_id",
                principalTable: "obligations",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE obligations SET kind = 'Debt' WHERE id IN (SELECT advance_obligation_id FROM installment_fundings);");

            migrationBuilder.DropForeignKey(
                name: "fk_commission_collections_cash_movements_movement_id",
                table: "commission_collections");

            migrationBuilder.DropForeignKey(
                name: "fk_commission_collections_users_reversed_by_id",
                table: "commission_collections");

            migrationBuilder.DropForeignKey(
                name: "fk_commissions_obligations_obligation_id",
                table: "commissions");

            migrationBuilder.DropIndex(
                name: "ix_commissions_obligation_id",
                table: "commissions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_commissions_settled",
                table: "commissions");

            migrationBuilder.DropIndex(
                name: "ix_commission_collections_movement_id",
                table: "commission_collections");

            migrationBuilder.DropIndex(
                name: "ix_commission_collections_reversed_by_id",
                table: "commission_collections");

            migrationBuilder.DropColumn(
                name: "obligation_id",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "settled",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "movement_id",
                table: "commission_collections");

            migrationBuilder.DropColumn(
                name: "reversed_at",
                table: "commission_collections");

            migrationBuilder.DropColumn(
                name: "reversed_by_id",
                table: "commission_collections");
        }
    }
}
