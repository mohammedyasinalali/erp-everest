using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Everest.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlertTimes : Migration
    {
        /// <summary>The moment a version 7 id was made at: its first 48 bits, in milliseconds.</summary>
        private const string MadeAt = "to_timestamp(('x' || substr(replace(id::text, '-', ''), 1, 12))::bit(48)::bigint / 1000.0)";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // An alert and its notices were added while the save was already under way, and were saved with no time at
            // all. A record's id is made when the record is, and starts with that moment in milliseconds: the time is
            // read back from it. A notice read since then keeps the time it was read at as its last change.
            foreach (var table in new[] { "alerts", "notifications" })
            {
                migrationBuilder.Sql($"""
                    UPDATE {table}
                    SET created_at = {MadeAt},
                        updated_at = CASE WHEN updated_at < '1900-01-01' THEN {MadeAt} ELSE updated_at END
                    WHERE created_at < '1900-01-01' AND substr(id::text, 15, 1) = '7';
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
