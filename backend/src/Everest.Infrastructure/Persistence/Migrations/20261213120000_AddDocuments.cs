using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "uploaded_by_id",
                table: "agent_documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "documents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: true),
                    university_id = table.Column<Guid>(type: "uuid", nullable: true),
                    party_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    archived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    archived_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    archive_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_documents", x => x.id);
                    table.CheckConstraint("ck_documents_archive", "(archived_at IS NULL) = (archived_by_id IS NULL) AND (archived_at IS NULL) = (archive_reason IS NULL)");
                    table.CheckConstraint("ck_documents_party", "CASE category\n    WHEN 'Employee' THEN employee_id IS NOT NULL AND university_id IS NULL AND party_name IS NULL\n    WHEN 'University' THEN university_id IS NOT NULL AND employee_id IS NULL AND party_name IS NULL\n    WHEN 'Company' THEN party_name IS NOT NULL AND employee_id IS NULL AND university_id IS NULL\n    WHEN 'Handover' THEN party_name IS NOT NULL AND employee_id IS NULL AND university_id IS NULL\n    WHEN 'CompanyInfo' THEN party_name IS NULL AND employee_id IS NULL AND university_id IS NULL\n    ELSE FALSE\nEND");
                    table.ForeignKey(
                        name: "fk_documents_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_documents_universities_university_id",
                        column: x => x.university_id,
                        principalTable: "universities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_documents_users_archived_by_id",
                        column: x => x.archived_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "document_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: true),
                    file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_document_versions", x => x.id);
                    table.CheckConstraint("ck_document_versions_dates", "ends_on IS NULL OR ends_on >= starts_on");
                    table.ForeignKey(
                        name: "fk_document_versions_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_document_versions_stored_files_file_id",
                        column: x => x.file_id,
                        principalTable: "stored_files",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_document_versions_users_uploaded_by_id",
                        column: x => x.uploaded_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_agent_documents_uploaded_by_id",
                table: "agent_documents",
                column: "uploaded_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_document_versions_document_id_number",
                table: "document_versions",
                columns: new[] { "document_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_document_versions_ends_on",
                table: "document_versions",
                column: "ends_on");

            migrationBuilder.CreateIndex(
                name: "ix_document_versions_file_id",
                table: "document_versions",
                column: "file_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_document_versions_uploaded_by_id",
                table: "document_versions",
                column: "uploaded_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_documents_archived_by_id",
                table: "documents",
                column: "archived_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_documents_employee_id",
                table: "documents",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_documents_university_id",
                table: "documents",
                column: "university_id");

            migrationBuilder.AddForeignKey(
                name: "fk_agent_documents_asp_net_users_uploaded_by_id",
                table: "agent_documents",
                column: "uploaded_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Arabic spelling variants match each other in search: diacritics and tatweel are dropped,
            // أإآ become ا, ة becomes ه and ى becomes ي.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION everest_normalize(value text) RETURNS text
                LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE
                AS $$
                    SELECT translate(regexp_replace(lower(value), E'[\u064B-\u0652\u0640]', '', 'g'), 'أإآةى', 'اااهي')
                $$;
                """);

            migrationBuilder.Sql(
                """
                CREATE VIEW document_index AS
                SELECT
                    'document' AS source,
                    d.id,
                    d.category,
                    d.title,
                    COALESCE(e.full_name, u.name, d.party_name) AS party,
                    v.starts_on,
                    v.ends_on,
                    v.file_id,
                    v.uploaded_by_id,
                    v.created_at AS uploaded_at,
                    d.archived_at,
                    everest_normalize(concat_ws(' ', d.title, e.full_name, u.name, d.party_name)) AS search_text
                FROM documents d
                JOIN LATERAL (
                    SELECT * FROM document_versions WHERE document_id = d.id ORDER BY number DESC LIMIT 1
                ) v ON TRUE
                LEFT JOIN employees e ON e.id = d.employee_id
                LEFT JOIN universities u ON u.id = d.university_id
                UNION ALL
                SELECT
                    'agent',
                    p.id,
                    CASE p.type WHEN 'PayoutReceipt' THEN 'Handover' ELSE 'Agent' END,
                    p.title,
                    a.full_name,
                    CASE p.type WHEN 'AgencyContract' THEN a.contract_starts_on END,
                    CASE p.type WHEN 'AgencyContract' THEN a.contract_ends_on END,
                    p.file_id,
                    p.uploaded_by_id,
                    p.created_at,
                    NULL::timestamptz,
                    everest_normalize(concat_ws(' ', p.title, a.full_name))
                FROM (
                    SELECT *, row_number() OVER (
                        -- Receipts and "other" papers stand alone; the rest replace each other.
                        PARTITION BY agent_id, CASE WHEN type IN ('PayoutReceipt', 'Other') THEN id::text ELSE type END
                        ORDER BY created_at DESC, id DESC) AS newest
                    FROM agent_documents
                ) p
                JOIN agents a ON a.id = p.agent_id
                WHERE p.newest = 1;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW document_index;");
            migrationBuilder.Sql("DROP FUNCTION everest_normalize(text);");

            migrationBuilder.DropForeignKey(
                name: "fk_agent_documents_asp_net_users_uploaded_by_id",
                table: "agent_documents");

            migrationBuilder.DropTable(
                name: "document_versions");

            migrationBuilder.DropTable(
                name: "documents");

            migrationBuilder.DropIndex(
                name: "ix_agent_documents_uploaded_by_id",
                table: "agent_documents");

            migrationBuilder.DropColumn(
                name: "uploaded_by_id",
                table: "agent_documents");
        }
    }
}
