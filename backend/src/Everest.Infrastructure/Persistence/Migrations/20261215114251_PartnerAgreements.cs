using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PartnerAgreements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "agreement_id",
                table: "applications",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "route_note",
                table: "applications",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "route_set_at",
                table: "applications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "route_set_by_id",
                table: "applications",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "partners",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    university_id = table.Column<Guid>(type: "uuid", nullable: true),
                    country = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    contact = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_partners", x => x.id);
                    table.CheckConstraint("ck_partners_university", "(kind = 'University') = (university_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_partners_universities_university_id",
                        column: x => x.university_id,
                        principalTable: "universities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "agreements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    partner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_basis = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    @base = table.Column<string>(name: "base", type: "character varying(32)", maxLength: 32, nullable: false),
                    rate_kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    discounts = table.Column<string>(type: "jsonb", nullable: false),
                    conditions = table.Column<string>(type: "jsonb", nullable: false),
                    collection = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    university_ids = table.Column<string>(type: "jsonb", nullable: false),
                    exceptions = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    activated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    activated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agreements", x => x.id);
                    table.CheckConstraint("ck_agreements_dates", "ends_on IS NULL OR ends_on >= effective_from - 1");
                    table.CheckConstraint("ck_agreements_rate", "rate >= 0 AND (rate_kind <> 'Percent' OR rate <= 100)");
                    table.ForeignKey(
                        name: "fk_agreements_asp_net_users_activated_by_id",
                        column: x => x.activated_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_agreements_partners_partner_id",
                        column: x => x.partner_id,
                        principalTable: "partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_applications_agreement_id",
                table: "applications",
                column: "agreement_id");

            migrationBuilder.CreateIndex(
                name: "ix_applications_route_set_by_id",
                table: "applications",
                column: "route_set_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_agreements_activated_by_id",
                table: "agreements",
                column: "activated_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_agreements_partner_id_status",
                table: "agreements",
                columns: new[] { "partner_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_agreements_partner_id_version",
                table: "agreements",
                columns: new[] { "partner_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_agreements_one_draft",
                table: "agreements",
                column: "partner_id",
                unique: true,
                filter: "status = 'Draft'");

            migrationBuilder.CreateIndex(
                name: "ix_partners_name",
                table: "partners",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "ix_partners_university_id",
                table: "partners",
                column: "university_id",
                unique: true,
                filter: "university_id IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_applications_agreements_agreement_id",
                table: "applications",
                column: "agreement_id",
                principalTable: "agreements",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_applications_users_route_set_by_id",
                table: "applications",
                column: "route_set_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_applications_agreements_agreement_id",
                table: "applications");

            migrationBuilder.DropForeignKey(
                name: "fk_applications_users_route_set_by_id",
                table: "applications");

            migrationBuilder.DropTable(
                name: "agreements");

            migrationBuilder.DropTable(
                name: "partners");

            migrationBuilder.DropIndex(
                name: "ix_applications_agreement_id",
                table: "applications");

            migrationBuilder.DropIndex(
                name: "ix_applications_route_set_by_id",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "agreement_id",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "route_note",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "route_set_at",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "route_set_by_id",
                table: "applications");
        }
    }
}
