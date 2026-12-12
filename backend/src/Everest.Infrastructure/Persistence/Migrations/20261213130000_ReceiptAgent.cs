using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReceiptAgent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "agent_id",
                table: "payment_receipts",
                type: "uuid",
                nullable: true);

            // Receipts from before this change: the student's agent now is the best we know.
            migrationBuilder.Sql("""
                UPDATE payment_receipts r
                SET agent_id = s.agent_id
                FROM installments i
                JOIN enrollments e ON e.id = i.enrollment_id
                JOIN students s ON s.id = e.student_id
                WHERE r.installment_id = i.id;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_payment_receipts_agent_id",
                table: "payment_receipts",
                column: "agent_id");

            migrationBuilder.AddForeignKey(
                name: "fk_payment_receipts_agents_agent_id",
                table: "payment_receipts",
                column: "agent_id",
                principalTable: "agents",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_payment_receipts_agents_agent_id",
                table: "payment_receipts");

            migrationBuilder.DropIndex(
                name: "ix_payment_receipts_agent_id",
                table: "payment_receipts");

            migrationBuilder.DropColumn(
                name: "agent_id",
                table: "payment_receipts");
        }
    }
}
