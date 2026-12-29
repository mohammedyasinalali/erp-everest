using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DocumentArchive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_documents_party",
                table: "documents");

            migrationBuilder.AddColumn<string>(
                name: "department",
                table: "documents",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_secret",
                table: "documents",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "number",
                table: "documents",
                type: "bigint",
                nullable: false,
                defaultValue: 0L)
                .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn);

            migrationBuilder.AlterColumn<Guid>(
                name: "file_id",
                table: "document_versions",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "external_url",
                table: "document_versions",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "document_grants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    granted_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_document_grants", x => x.id);
                    table.ForeignKey(
                        name: "fk_document_grants_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_document_grants_users_granted_by_id",
                        column: x => x.granted_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_document_grants_users_revoked_by_id",
                        column: x => x.revoked_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_document_grants_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "document_links",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_document_links", x => x.id);
                    table.ForeignKey(
                        name: "fk_document_links_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_document_links_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_documents_number",
                table: "documents",
                column: "number",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_documents_party",
                table: "documents",
                sql: "CASE category\n    WHEN 'Employee' THEN employee_id IS NOT NULL AND university_id IS NULL AND party_name IS NULL\n    WHEN 'University' THEN university_id IS NOT NULL AND employee_id IS NULL AND party_name IS NULL\n    WHEN 'Company' THEN party_name IS NOT NULL AND employee_id IS NULL AND university_id IS NULL\n    WHEN 'Handover' THEN party_name IS NOT NULL AND employee_id IS NULL AND university_id IS NULL\n    WHEN 'CompanyInfo' THEN party_name IS NULL AND employee_id IS NULL AND university_id IS NULL\n    WHEN 'Receipt' THEN party_name IS NULL AND employee_id IS NULL AND university_id IS NULL\n    ELSE FALSE\nEND");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_versions_source",
                table: "document_versions",
                sql: "(file_id IS NULL) <> (external_url IS NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_document_grants_document_id",
                table: "document_grants",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "ix_document_grants_granted_by_id",
                table: "document_grants",
                column: "granted_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_document_grants_revoked_by_id",
                table: "document_grants",
                column: "revoked_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_document_grants_user_id_ends_at",
                table: "document_grants",
                columns: new[] { "user_id", "ends_at" });

            migrationBuilder.CreateIndex(
                name: "ix_document_links_created_by_id",
                table: "document_links",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_document_links_document_id_kind_target_id",
                table: "document_links",
                columns: new[] { "document_id", "kind", "target_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_document_links_kind_target_id",
                table: "document_links",
                columns: new[] { "kind", "target_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "document_grants");

            migrationBuilder.DropTable(
                name: "document_links");

            migrationBuilder.DropIndex(
                name: "ix_documents_number",
                table: "documents");

            migrationBuilder.DropCheckConstraint(
                name: "ck_documents_party",
                table: "documents");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_versions_source",
                table: "document_versions");

            migrationBuilder.DropColumn(
                name: "department",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "is_secret",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "number",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "external_url",
                table: "document_versions");

            migrationBuilder.AlterColumn<Guid>(
                name: "file_id",
                table: "document_versions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_documents_party",
                table: "documents",
                sql: "CASE category\n    WHEN 'Employee' THEN employee_id IS NOT NULL AND university_id IS NULL AND party_name IS NULL\n    WHEN 'University' THEN university_id IS NOT NULL AND employee_id IS NULL AND party_name IS NULL\n    WHEN 'Company' THEN party_name IS NOT NULL AND employee_id IS NULL AND university_id IS NULL\n    WHEN 'Handover' THEN party_name IS NOT NULL AND employee_id IS NULL AND university_id IS NULL\n    WHEN 'CompanyInfo' THEN party_name IS NULL AND employee_id IS NULL AND university_id IS NULL\n    ELSE FALSE\nEND");
        }
    }
}
