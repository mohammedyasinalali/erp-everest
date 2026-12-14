using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgentOwners : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "credited_at",
                table: "enrollments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "credited_owner_id",
                table: "enrollments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "owner_id",
                table: "agents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "portfolio",
                table: "agents",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "agent_owner_periods",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    applies_from_year = table.Column<int>(type: "integer", nullable: false),
                    approved_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent_owner_periods", x => x.id);
                    table.CheckConstraint("ck_agent_owner_periods_dates", "ended_at IS NULL OR ended_at >= started_at");
                    table.ForeignKey(
                        name: "fk_agent_owner_periods_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_agent_owner_periods_asp_net_users_approved_by_id",
                        column: x => x.approved_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_agent_owner_periods_asp_net_users_owner_id",
                        column: x => x.owner_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "agent_transfers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_owner_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    applies_from_year = table.Column<int>(type: "integer", nullable: false),
                    requested_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    reviewed_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    review_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent_transfers", x => x.id);
                    table.ForeignKey(
                        name: "fk_agent_transfers_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_agent_transfers_asp_net_users_from_owner_id",
                        column: x => x.from_owner_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_agent_transfers_asp_net_users_requested_by_id",
                        column: x => x.requested_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_agent_transfers_asp_net_users_reviewed_by_id",
                        column: x => x.reviewed_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_agent_transfers_asp_net_users_to_owner_id",
                        column: x => x.to_owner_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_enrollments_credited_owner_id",
                table: "enrollments",
                column: "credited_owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_agents_owner_id",
                table: "agents",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_agents_portfolio",
                table: "agents",
                column: "portfolio");

            migrationBuilder.CreateIndex(
                name: "ix_agent_owner_periods_approved_by_id",
                table: "agent_owner_periods",
                column: "approved_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_owner_periods_owner_id",
                table: "agent_owner_periods",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ux_agent_owner_periods_current",
                table: "agent_owner_periods",
                column: "agent_id",
                unique: true,
                filter: "ended_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_agent_transfers_from_owner_id",
                table: "agent_transfers",
                column: "from_owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_transfers_requested_by_id",
                table: "agent_transfers",
                column: "requested_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_transfers_reviewed_by_id",
                table: "agent_transfers",
                column: "reviewed_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_transfers_to_owner_id",
                table: "agent_transfers",
                column: "to_owner_id");

            migrationBuilder.CreateIndex(
                name: "ux_agent_transfers_one_pending",
                table: "agent_transfers",
                column: "agent_id",
                unique: true,
                filter: "status = 'Pending'");

            migrationBuilder.AddForeignKey(
                name: "fk_agents_asp_net_users_owner_id",
                table: "agents",
                column: "owner_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_enrollments_users_credited_owner_id",
                table: "enrollments",
                column: "credited_owner_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_agents_asp_net_users_owner_id",
                table: "agents");

            migrationBuilder.DropForeignKey(
                name: "fk_enrollments_users_credited_owner_id",
                table: "enrollments");

            migrationBuilder.DropTable(
                name: "agent_owner_periods");

            migrationBuilder.DropTable(
                name: "agent_transfers");

            migrationBuilder.DropIndex(
                name: "ix_enrollments_credited_owner_id",
                table: "enrollments");

            migrationBuilder.DropIndex(
                name: "ix_agents_owner_id",
                table: "agents");

            migrationBuilder.DropIndex(
                name: "ix_agents_portfolio",
                table: "agents");

            migrationBuilder.DropColumn(
                name: "credited_at",
                table: "enrollments");

            migrationBuilder.DropColumn(
                name: "credited_owner_id",
                table: "enrollments");

            migrationBuilder.DropColumn(
                name: "owner_id",
                table: "agents");

            migrationBuilder.DropColumn(
                name: "portfolio",
                table: "agents");
        }
    }
}
