using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountGroups : Migration
    {
        // Every account without a rubro gets one of its own, with the same name and nature,
        // and the rubro's id is the account's id. Idempotent: a later migration runs it again,
        // for accounts created by old code during the deploy, before making group_id required.
        public const string BackfillSql = """
            INSERT INTO account_groups (id, user_id, name, nature)
            SELECT a.id, a.user_id, LEFT(a.name, 100), a.nature
            FROM accounts a
            WHERE a.group_id IS NULL
              AND NOT EXISTS (SELECT 1 FROM account_groups g WHERE g.id = a.id);

            UPDATE accounts SET group_id = id WHERE group_id IS NULL;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "group_id",
                table: "accounts",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "account_groups",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    nature = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_account_groups", x => x.id);
                    table.ForeignKey(
                        name: "fk_account_groups_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_accounts_group_id",
                table: "accounts",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ix_account_groups_user_id_nature",
                table: "account_groups",
                columns: new[] { "user_id", "nature" });

            migrationBuilder.AddForeignKey(
                name: "fk_accounts_account_groups_group_id",
                table: "accounts",
                column: "group_id",
                principalTable: "account_groups",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(BackfillSql);

            // Supabase's ensure_rls trigger already does this for every new table; stated here
            // too so the table never relies on that alone to be closed to Supabase's public API.
            migrationBuilder.Sql("ALTER TABLE account_groups ENABLE ROW LEVEL SECURITY;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_accounts_account_groups_group_id",
                table: "accounts");

            migrationBuilder.DropTable(
                name: "account_groups");

            migrationBuilder.DropIndex(
                name: "ix_accounts_group_id",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "group_id",
                table: "accounts");
        }
    }
}
