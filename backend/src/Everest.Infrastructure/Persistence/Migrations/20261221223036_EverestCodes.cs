using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EverestCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // EVR-00013: five digits at least, more once the students pass 99999 (lpad alone would cut them).
            migrationBuilder.Sql("""
                CREATE FUNCTION next_student_code() RETURNS text LANGUAGE sql AS $$
                    SELECT 'EVR-' || lpad(n::text, greatest(5, length(n::text)), '0') FROM nextval('student_code_seq') AS n
                $$;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "code",
                table: "students",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValueSql: "next_student_code()",
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldDefaultValueSql: "'STU-' || lpad(nextval('student_code_seq')::text, 6, '0')");

            // The students on file keep their numbers: STU-000013 becomes EVR-00013.
            migrationBuilder.Sql("""
                UPDATE students SET code = 'EVR-' || lpad(n::text, greatest(5, length(n::text)), '0')
                FROM (SELECT id AS student_id, substring(code FROM 5)::bigint AS n FROM students WHERE code ~ '^STU-[0-9]+$') old
                WHERE students.id = old.student_id;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "code",
                table: "applications",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValueSql: "''",
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldDefaultValueSql: "'EVER-' || lpad(nextval('application_code_seq')::text, 6, '0')");

            // An application's code is its student's and its number among theirs: EVR-00013-1, EVR-00013-2. The lock on
            // the student's row lasts until the insert's transaction ends, so two made at once never share a number.
            migrationBuilder.Sql("""
                CREATE FUNCTION application_code() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE
                    student_code text;
                    next_number integer;
                BEGIN
                    IF NEW.code IS NOT NULL AND NEW.code <> '' THEN
                        RETURN NEW;
                    END IF;
                    SELECT code INTO student_code FROM students WHERE id = NEW.student_id FOR UPDATE;
                    SELECT coalesce(max(substring(code FROM length(student_code) + 2)::integer), 0) + 1 INTO next_number
                    FROM applications
                    WHERE student_id = NEW.student_id AND starts_with(code, student_code || '-')
                        AND substring(code FROM length(student_code) + 2) ~ '^[0-9]+$';
                    NEW.code := student_code || '-' || next_number;
                    RETURN NEW;
                END
                $$;
                CREATE TRIGGER applications_code BEFORE INSERT ON applications
                    FOR EACH ROW EXECUTE FUNCTION application_code();
                """);

            // The applications on file are numbered per student in the order they were made.
            migrationBuilder.Sql("""
                UPDATE applications SET code = s.code || '-' || numbered.n
                FROM (SELECT id, student_id, row_number() OVER (PARTITION BY student_id ORDER BY created_at, id) AS n FROM applications) numbered
                JOIN students s ON s.id = numbered.student_id
                WHERE applications.id = numbered.id;
                """);
            migrationBuilder.Sql("DROP SEQUENCE application_code_seq;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER applications_code ON applications; DROP FUNCTION application_code();");
            migrationBuilder.Sql("CREATE SEQUENCE application_code_seq;");
            migrationBuilder.Sql("""
                UPDATE applications SET code = 'EVER-' || lpad(nextval('application_code_seq')::text, 6, '0')
                FROM (SELECT id AS application_id FROM applications ORDER BY created_at, id) ordered
                WHERE applications.id = ordered.application_id;
                UPDATE students SET code = 'STU-' || lpad(substring(code FROM 5)::bigint::text, 6, '0') WHERE code ~ '^EVR-[0-9]+$';
                """);

            migrationBuilder.AlterColumn<string>(
                name: "code",
                table: "students",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValueSql: "'STU-' || lpad(nextval('student_code_seq')::text, 6, '0')",
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldDefaultValueSql: "next_student_code()");

            migrationBuilder.AlterColumn<string>(
                name: "code",
                table: "applications",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValueSql: "'EVER-' || lpad(nextval('application_code_seq')::text, 6, '0')",
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldDefaultValueSql: "''");

            migrationBuilder.Sql("DROP FUNCTION next_student_code();");
        }
    }
}
