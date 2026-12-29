using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgentRates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "agreed_amount",
                table: "commissions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "agreed_currency",
                table: "commissions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "agreed_kind",
                table: "commissions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "agreed_rate",
                table: "commissions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "difference_reason",
                table: "commissions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "agent_rates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    university_id = table.Column<Guid>(type: "uuid", nullable: true),
                    program_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent_rates", x => x.id);
                    table.CheckConstraint("ck_agent_rates_currency", "(kind = 'Fixed') = (currency IS NOT NULL)");
                    table.CheckConstraint("ck_agent_rates_days", "ends_on IS NULL OR ends_on >= starts_on");
                    table.CheckConstraint("ck_agent_rates_program", "program_id IS NULL OR university_id IS NOT NULL");
                    table.CheckConstraint("ck_agent_rates_value", "value > 0 AND (kind = 'Fixed' OR value <= 100)");
                    table.ForeignKey(
                        name: "fk_agent_rates_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_agent_rates_programs_program_id",
                        column: x => x.program_id,
                        principalTable: "programs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_agent_rates_universities_university_id",
                        column: x => x.university_id,
                        principalTable: "universities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_agent_rates_agent_id",
                table: "agent_rates",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_rates_program_id",
                table: "agent_rates",
                column: "program_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_rates_university_id",
                table: "agent_rates",
                column: "university_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "agent_rates");

            migrationBuilder.DropColumn(
                name: "agreed_amount",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "agreed_currency",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "agreed_kind",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "agreed_rate",
                table: "commissions");

            migrationBuilder.DropColumn(
                name: "difference_reason",
                table: "commissions");
        }
    }
}
