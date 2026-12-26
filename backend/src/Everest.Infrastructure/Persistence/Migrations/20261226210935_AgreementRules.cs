using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgreementRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A claim that said its loss was to come back from the agent meant all of it.
            migrationBuilder.Sql("""
                ALTER TABLE commission_claims ALTER COLUMN recover_from_agent DROP NOT NULL;
                ALTER TABLE commission_claims ALTER COLUMN recover_from_agent TYPE numeric(18,2)
                    USING CASE WHEN recover_from_agent THEN approved_loss END;
                """);

            migrationBuilder.AddColumn<Guid>(
                name: "recovery_id",
                table: "commission_claims",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "exclusive",
                table: "agreements",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "rules",
                table: "agreements",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.CreateTable(
                name: "commission_claim_files",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    claim_id = table.Column<Guid>(type: "uuid", nullable: false),
                    file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    added_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_commission_claim_files", x => x.id);
                    table.ForeignKey(
                        name: "fk_commission_claim_files_commission_claims_claim_id",
                        column: x => x.claim_id,
                        principalTable: "commission_claims",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_commission_claim_files_stored_files_file_id",
                        column: x => x.file_id,
                        principalTable: "stored_files",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_commission_claim_files_users_added_by_id",
                        column: x => x.added_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "commission_evidence",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    commission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    condition = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    proven_on = table.Column<DateOnly>(type: "date", nullable: false),
                    reference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    recorded_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_commission_evidence", x => x.id);
                    table.ForeignKey(
                        name: "fk_commission_evidence_partner_commissions_commission_id",
                        column: x => x.commission_id,
                        principalTable: "partner_commissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_commission_evidence_stored_files_file_id",
                        column: x => x.file_id,
                        principalTable: "stored_files",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_commission_evidence_users_recorded_by_id",
                        column: x => x.recorded_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_commission_claims_recovery_id",
                table: "commission_claims",
                column: "recovery_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_commission_claims_recovery",
                table: "commission_claims",
                sql: "recover_from_agent IS NULL OR (recover_from_agent > 0 AND recover_from_agent <= approved_loss)");

            migrationBuilder.CreateIndex(
                name: "ix_commission_claim_files_added_by_id",
                table: "commission_claim_files",
                column: "added_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_commission_claim_files_claim_id",
                table: "commission_claim_files",
                column: "claim_id");

            migrationBuilder.CreateIndex(
                name: "ix_commission_claim_files_file_id",
                table: "commission_claim_files",
                column: "file_id");

            migrationBuilder.CreateIndex(
                name: "ix_commission_evidence_commission_id_condition",
                table: "commission_evidence",
                columns: new[] { "commission_id", "condition" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_commission_evidence_file_id",
                table: "commission_evidence",
                column: "file_id");

            migrationBuilder.CreateIndex(
                name: "ix_commission_evidence_recorded_by_id",
                table: "commission_evidence",
                column: "recorded_by_id");

            migrationBuilder.AddForeignKey(
                name: "fk_commission_claims_obligations_recovery_id",
                table: "commission_claims",
                column: "recovery_id",
                principalTable: "obligations",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Conditions already ticked stay met, dated by the commission's last change: their proof wasn't kept.
            migrationBuilder.Sql("""
                INSERT INTO commission_evidence (id, commission_id, condition, proven_on, recorded_at, created_at, updated_at)
                SELECT gen_random_uuid(), c.id, m.condition, (c.updated_at AT TIME ZONE 'Europe/Istanbul')::date, c.updated_at, c.updated_at, c.updated_at
                FROM partner_commissions c CROSS JOIN LATERAL jsonb_array_elements_text(c.met_conditions) AS m(condition);
                """);

            migrationBuilder.DropColumn(
                name: "met_conditions",
                table: "partner_commissions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_commission_claims_obligations_recovery_id",
                table: "commission_claims");

            migrationBuilder.DropTable(
                name: "commission_claim_files");

            migrationBuilder.DropIndex(
                name: "ix_commission_claims_recovery_id",
                table: "commission_claims");

            migrationBuilder.DropCheckConstraint(
                name: "ck_commission_claims_recovery",
                table: "commission_claims");

            migrationBuilder.DropColumn(
                name: "recovery_id",
                table: "commission_claims");

            migrationBuilder.DropColumn(
                name: "exclusive",
                table: "agreements");

            migrationBuilder.DropColumn(
                name: "rules",
                table: "agreements");

            migrationBuilder.AddColumn<string>(
                name: "met_conditions",
                table: "partner_commissions",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.Sql("""
                UPDATE partner_commissions c SET met_conditions = m.list
                FROM (SELECT commission_id, jsonb_agg(condition) AS list FROM commission_evidence GROUP BY commission_id) m
                WHERE m.commission_id = c.id;
                """);

            migrationBuilder.DropTable(
                name: "commission_evidence");

            migrationBuilder.Sql("""
                ALTER TABLE commission_claims ALTER COLUMN recover_from_agent TYPE boolean USING recover_from_agent IS NOT NULL;
                ALTER TABLE commission_claims ALTER COLUMN recover_from_agent SET NOT NULL;
                """);
        }
    }
}
