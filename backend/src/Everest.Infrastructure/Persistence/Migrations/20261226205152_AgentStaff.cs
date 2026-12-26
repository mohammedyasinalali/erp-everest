using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgentStaff : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_users_agent_id",
                table: "users");

            migrationBuilder.AddColumn<Guid>(
                name: "parent_id",
                table: "agents",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "agent_contacts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    full_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    job_title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent_contacts", x => x.id);
                    table.ForeignKey(
                        name: "fk_agent_contacts_agents_agent_id",
                        column: x => x.agent_id,
                        principalTable: "agents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_users_agent_id",
                table: "users",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_agents_parent_id",
                table: "agents",
                column: "parent_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_agents_parent",
                table: "agents",
                sql: "parent_id <> id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_contacts_agent_id",
                table: "agent_contacts",
                column: "agent_id");

            migrationBuilder.AddForeignKey(
                name: "fk_agents_agents_parent_id",
                table: "agents",
                column: "parent_id",
                principalTable: "agents",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_agents_agents_parent_id",
                table: "agents");

            migrationBuilder.DropTable(
                name: "agent_contacts");

            migrationBuilder.DropIndex(
                name: "ix_users_agent_id",
                table: "users");

            migrationBuilder.DropIndex(
                name: "ix_agents_parent_id",
                table: "agents");

            migrationBuilder.DropCheckConstraint(
                name: "ck_agents_parent",
                table: "agents");

            migrationBuilder.DropColumn(
                name: "parent_id",
                table: "agents");

            migrationBuilder.CreateIndex(
                name: "ix_users_agent_id",
                table: "users",
                column: "agent_id",
                unique: true);
        }
    }
}
