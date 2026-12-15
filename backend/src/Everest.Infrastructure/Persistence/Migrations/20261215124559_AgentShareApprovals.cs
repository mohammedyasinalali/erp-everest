using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgentShareApprovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "approved_at",
                table: "commissions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "approved_by_id",
                table: "commissions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "entered_at",
                table: "commissions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "entered_by_id",
                table: "commissions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "payout_approved_at",
                table: "commissions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "payout_approved_by_id",
                table: "commissions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "payout_requested_at",
                table: "commissions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "payout_requested_by_id",
                table: "commissions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_commissions_approved_by_id",
                table: "commissions",
                column: "approved_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_commissions_entered_by_id",
                table: "commissions",
                column: "entered_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_commissions_payout_approved_by_id",
                table: "commissions",
                column: "payout_approved_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_commissions_payout_requested_by_id",
                table: "commissions",
                column: "payout_requested_by_id");

            migrationBuilder.AddForeignKey(
                name: "fk_commissions_users_approved_by_id",
                table: "commissions",
                column: "approved_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_commissions_users_entered_by_id",
                table: "commissions",
                column: "entered_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_commissions_users_payout_approved_by_id",
                table: "commissions",
                column: "payout_approved_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_commissions_users_payout_requested_by_id",
                table: "commissions",
                column: "payout_requested_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_commissions_users_approved_by_id",
                table: "commissions");

            migrationBuilder.DropForeignKey(
                name: "fk_commissions_users_entered_by_id",
                table: "commissions");

            migrationBuilder.DropForeignKey(
                name: "fk_commissions_users_payout_approved_by_id",
                table: "commissions");

            migrationBuilder.DropForeignKey(
                name: "fk_commissions_users_payout_requested_by_id",
                table: "commissions");

            migrationBuilder.DropIndex(
                name: "ix_commissions_approved_by_id",
                table: "commissions");

            migrationBuilder.DropIndex(
                name: "ix_commissions_entered_by_id",
                table: "commissions");

            migrationBuilder.DropIndex(
                name: "ix_commissions_payout_approved_by_id",
                table: "commissions");

            migrationBuilder.DropIndex(
                name: "ix_commissions_payout_requested_by_id",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "approved_at",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "approved_by_id",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "entered_at",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "entered_by_id",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "payout_approved_at",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "payout_approved_by_id",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "payout_requested_at",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "payout_requested_by_id",
                table: "commissions");
        }
    }
}
