using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Grants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "grants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    partner_id = table.Column<Guid>(type: "uuid", nullable: true),
                    agreement_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_reference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    commission_collection_id = table.Column<Guid>(type: "uuid", nullable: true),
                    university_id = table.Column<Guid>(type: "uuid", nullable: false),
                    faculties = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    exceptions = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    language = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    valid_until = table.Column<DateOnly>(type: "date", nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    nominal_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    cash_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    valuation = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    valued_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    valued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    market_price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    market_price_on = table.Column<DateOnly>(type: "date", nullable: true),
                    loss_floor = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    loss_approved_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    loss_approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    loss_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    received_on = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    replaces_id = table.Column<Guid>(type: "uuid", nullable: true),
                    replaced_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    swap_difference = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    withdrawn_for = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    withdrawn_on = table.Column<DateOnly>(type: "date", nullable: true),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_grants", x => x.id);
                    table.CheckConstraint("ck_grants_cash_cost", "cash_cost >= 0");
                    table.CheckConstraint("ck_grants_nominal_value", "nominal_value > 0");
                    table.CheckConstraint("ck_grants_valuation", "valuation IS NULL OR valuation > 0");
                    table.ForeignKey(
                        name: "fk_grants_agreements_agreement_id",
                        column: x => x.agreement_id,
                        principalTable: "agreements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grants_commission_collections_commission_collection_id",
                        column: x => x.commission_collection_id,
                        principalTable: "commission_collections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grants_grants_replaced_by_id",
                        column: x => x.replaced_by_id,
                        principalTable: "grants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grants_grants_replaces_id",
                        column: x => x.replaces_id,
                        principalTable: "grants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grants_partners_partner_id",
                        column: x => x.partner_id,
                        principalTable: "partners",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grants_universities_university_id",
                        column: x => x.university_id,
                        principalTable: "universities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grants_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grants_users_loss_approved_by_id",
                        column: x => x.loss_approved_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grants_users_valued_by_id",
                        column: x => x.valued_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "grant_sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    grant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    original_grant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    buyer = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    buyer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    buyer_name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    seller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    capital = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    direct_costs = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    sold_on = table.Column<DateOnly>(type: "date", nullable: false),
                    document_ref = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    application_id = table.Column<Guid>(type: "uuid", nullable: true),
                    issuance = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    delivered_on = table.Column<DateOnly>(type: "date", nullable: true),
                    obligation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    loss_approved = table.Column<bool>(type: "boolean", nullable: false),
                    loss_approved_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    cancelled_for = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    cancelled_on = table.Column<DateOnly>(type: "date", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    refund = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_grant_sales", x => x.id);
                    table.CheckConstraint("ck_grant_sales_direct_costs", "direct_costs >= 0");
                    table.CheckConstraint("ck_grant_sales_price", "price > 0");
                    table.ForeignKey(
                        name: "fk_grant_sales_applications_application_id",
                        column: x => x.application_id,
                        principalTable: "applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grant_sales_grants_grant_id",
                        column: x => x.grant_id,
                        principalTable: "grants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grant_sales_grants_original_grant_id",
                        column: x => x.original_grant_id,
                        principalTable: "grants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grant_sales_obligations_obligation_id",
                        column: x => x.obligation_id,
                        principalTable: "obligations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grant_sales_users_loss_approved_by_id",
                        column: x => x.loss_approved_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_grant_sales_users_seller_id",
                        column: x => x.seller_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_grant_sales_application_id",
                table: "grant_sales",
                column: "application_id");

            migrationBuilder.CreateIndex(
                name: "ix_grant_sales_buyer_buyer_id",
                table: "grant_sales",
                columns: new[] { "buyer", "buyer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_grant_sales_grant_id",
                table: "grant_sales",
                column: "grant_id",
                unique: true,
                filter: "status = 'Active'");

            migrationBuilder.CreateIndex(
                name: "ix_grant_sales_loss_approved_by_id",
                table: "grant_sales",
                column: "loss_approved_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_grant_sales_obligation_id",
                table: "grant_sales",
                column: "obligation_id");

            migrationBuilder.CreateIndex(
                name: "ix_grant_sales_original_grant_id",
                table: "grant_sales",
                column: "original_grant_id");

            migrationBuilder.CreateIndex(
                name: "ix_grant_sales_seller_id",
                table: "grant_sales",
                column: "seller_id");

            migrationBuilder.CreateIndex(
                name: "ix_grant_sales_sold_on",
                table: "grant_sales",
                column: "sold_on");

            migrationBuilder.CreateIndex(
                name: "ix_grants_agreement_id",
                table: "grants",
                column: "agreement_id");

            migrationBuilder.CreateIndex(
                name: "ix_grants_commission_collection_id",
                table: "grants",
                column: "commission_collection_id");

            migrationBuilder.CreateIndex(
                name: "ix_grants_created_by_id",
                table: "grants",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_grants_loss_approved_by_id",
                table: "grants",
                column: "loss_approved_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_grants_number",
                table: "grants",
                column: "number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_grants_partner_id",
                table: "grants",
                column: "partner_id");

            migrationBuilder.CreateIndex(
                name: "ix_grants_replaced_by_id",
                table: "grants",
                column: "replaced_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_grants_replaces_id",
                table: "grants",
                column: "replaces_id");

            migrationBuilder.CreateIndex(
                name: "ix_grants_status",
                table: "grants",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_grants_university_id",
                table: "grants",
                column: "university_id");

            migrationBuilder.CreateIndex(
                name: "ix_grants_valued_by_id",
                table: "grants",
                column: "valued_by_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "grant_sales");

            migrationBuilder.DropTable(
                name: "grants");
        }
    }
}
