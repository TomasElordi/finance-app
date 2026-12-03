using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api.Migrations
{
    /// <summary>
    /// A user can't have two people with the same name ignoring case. CardService checks it
    /// before inserting, but two requests at once both passed the check; the index decides.
    /// EF can't model an index on lower(name), so it's plain SQL and the model snapshot
    /// doesn't change.
    /// </summary>
    public partial class UniquePersonNamePerUser : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing duplicates must be merged by hand first. Fail with a generic message:
            // the index's own error would print the clashing name in the (public) deploy log.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM people GROUP BY user_id, lower(name) HAVING count(*) > 1) THEN
                        RAISE EXCEPTION 'people has names repeated per user (ignoring case); merge them before this migration';
                    END IF;
                END $$;
                """);
            migrationBuilder.Sql("CREATE UNIQUE INDEX ix_people_user_id_lower_name ON people (user_id, lower(name));");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_people_user_id_lower_name;");
        }
    }
}
