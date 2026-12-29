using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Markets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "responsible_id",
                table: "students",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "market_id",
                table: "agents",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "markets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name_ar = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    name_en = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    name_tr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_founder = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_markets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "student_responsibles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    set_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_student_responsibles", x => x.id);
                    table.CheckConstraint("ck_student_responsibles_dates", "ended_at IS NULL OR ended_at >= started_at");
                    table.ForeignKey(
                        name: "fk_student_responsibles_students_student_id",
                        column: x => x.student_id,
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_student_responsibles_users_set_by_id",
                        column: x => x.set_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_student_responsibles_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "user_markets",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    market_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_markets", x => new { x.user_id, x.market_id });
                    table.ForeignKey(
                        name: "fk_user_markets_markets_market_id",
                        column: x => x.market_id,
                        principalTable: "markets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_user_markets_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_students_responsible_id",
                table: "students",
                column: "responsible_id");

            migrationBuilder.CreateIndex(
                name: "ix_agents_market_id",
                table: "agents",
                column: "market_id");

            migrationBuilder.CreateIndex(
                name: "ix_markets_name_ar",
                table: "markets",
                column: "name_ar",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_markets_name_en",
                table: "markets",
                column: "name_en",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_markets_name_tr",
                table: "markets",
                column: "name_tr",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_student_responsibles_set_by_id",
                table: "student_responsibles",
                column: "set_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_student_responsibles_user_id",
                table: "student_responsibles",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_student_responsibles_current",
                table: "student_responsibles",
                column: "student_id",
                unique: true,
                filter: "ended_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_user_markets_market_id",
                table: "user_markets",
                column: "market_id");

            migrationBuilder.AddForeignKey(
                name: "fk_agents_markets_market_id",
                table: "agents",
                column: "market_id",
                principalTable: "markets",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_students_users_responsible_id",
                table: "students",
                column: "responsible_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // The markets of today: what was fixed in the code becomes rows the management can add to. The ids are Market.ArabId…
            migrationBuilder.Sql("""
                INSERT INTO markets (id, name_ar, name_en, name_tr, is_founder, is_active, created_at, updated_at) VALUES
                    ('0199a000-0000-7000-8000-000000000001', 'السوق العربي', 'Arab market', 'Arap pazarı', false, true, now(), now()),
                    ('0199a000-0000-7000-8000-000000000002', 'السوق الإيراني', 'Iranian market', 'İran pazarı', false, true, now(), now()),
                    ('0199a000-0000-7000-8000-000000000003', 'السوق التركماني', 'Turkmen market', 'Türkmen pazarı', false, true, now(), now()),
                    ('0199a000-0000-7000-8000-000000000004', 'محفظة المؤسس', 'Founder''s portfolio', 'Kurucu portföyü', true, true, now(), now());

                UPDATE agents SET market_id = CASE portfolio
                    WHEN 'Arab' THEN '0199a000-0000-7000-8000-000000000001'::uuid
                    WHEN 'Iranian' THEN '0199a000-0000-7000-8000-000000000002'::uuid
                    WHEN 'Founder' THEN '0199a000-0000-7000-8000-000000000004'::uuid
                END;
                """);

            // Each market manager keeps their market. Everyone else on the staff saw every market until now, so they start
            // with all of them and the management narrows it from the accounts page.
            migrationBuilder.Sql("""
                INSERT INTO user_markets (user_id, market_id)
                SELECT id, CASE position
                    WHEN 'ArabMarketManager' THEN '0199a000-0000-7000-8000-000000000001'::uuid
                    ELSE '0199a000-0000-7000-8000-000000000002'::uuid END
                FROM users WHERE position IN ('ArabMarketManager', 'IranianMarketManager');

                INSERT INTO user_markets (user_id, market_id)
                SELECT u.id, m.id FROM users u CROSS JOIN markets m
                WHERE u.position IS NOT NULL AND u.position NOT IN ('Ceo', 'Deputy', 'ArabMarketManager', 'IranianMarketManager');

                -- Their sign-in still carries the old position: the new stamp makes them sign in again.
                UPDATE users SET position = 'MarketManager', security_stamp = gen_random_uuid()::text
                WHERE position IN ('ArabMarketManager', 'IranianMarketManager');
                """);

            // The students who came directly belong to the consultant whose inquiry they were.
            migrationBuilder.Sql("""
                INSERT INTO student_responsibles (id, student_id, user_id, started_at, created_at, updated_at)
                SELECT gen_random_uuid(), first.student_id, first.consultant_id, first.at, now(), now()
                FROM (SELECT DISTINCT ON (l.student_id) l.student_id, l.consultant_id, coalesce(l.converted_at, l.created_at) AS at
                      FROM leads l JOIN students s ON s.id = l.student_id
                      WHERE s.agent_id IS NULL
                      ORDER BY l.student_id, coalesce(l.converted_at, l.created_at)) first;
                UPDATE students SET responsible_id = r.user_id FROM student_responsibles r WHERE r.student_id = students.id;
                """);

            migrationBuilder.DropIndex(
                name: "ix_agents_portfolio",
                table: "agents");

            migrationBuilder.DropColumn(
                name: "portfolio",
                table: "agents");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "portfolio",
                table: "agents",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            // A market added since has no place in the old code: its agents go back without one.
            migrationBuilder.Sql("""
                UPDATE agents SET portfolio = CASE market_id
                    WHEN '0199a000-0000-7000-8000-000000000001'::uuid THEN 'Arab'
                    WHEN '0199a000-0000-7000-8000-000000000002'::uuid THEN 'Iranian'
                    WHEN '0199a000-0000-7000-8000-000000000004'::uuid THEN 'Founder'
                END;
                UPDATE users SET security_stamp = gen_random_uuid()::text, position = CASE
                    WHEN EXISTS (SELECT 1 FROM user_markets m WHERE m.user_id = users.id
                                 AND m.market_id = '0199a000-0000-7000-8000-000000000001'::uuid) THEN 'ArabMarketManager'
                    WHEN EXISTS (SELECT 1 FROM user_markets m WHERE m.user_id = users.id
                                 AND m.market_id = '0199a000-0000-7000-8000-000000000002'::uuid) THEN 'IranianMarketManager'
                    ELSE 'Employee' END
                WHERE position = 'MarketManager';
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_agents_markets_market_id",
                table: "agents");

            migrationBuilder.DropForeignKey(
                name: "fk_students_users_responsible_id",
                table: "students");

            migrationBuilder.DropTable(
                name: "student_responsibles");

            migrationBuilder.DropTable(
                name: "user_markets");

            migrationBuilder.DropTable(
                name: "markets");

            migrationBuilder.DropIndex(
                name: "ix_students_responsible_id",
                table: "students");

            migrationBuilder.DropIndex(
                name: "ix_agents_market_id",
                table: "agents");

            migrationBuilder.DropColumn(
                name: "responsible_id",
                table: "students");

            migrationBuilder.DropColumn(
                name: "market_id",
                table: "agents");

            migrationBuilder.CreateIndex(
                name: "ix_agents_portfolio",
                table: "agents",
                column: "portfolio");
        }
    }
}
