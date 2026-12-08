using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api.Migrations
{
    /// <inheritdoc />
    public partial class BudgetsByAccount : Migration
    {
        // Each rubro's budget goes to one of its accounts: the one that spent the most in that
        // month (net, like the budget summary), or with no spending, the first active one by name.
        // Budgets of rubros without accounts are dropped: nothing could spend against them.
        // Computed first, because a rubro's id can be an account's id (phase 1 gave each rubro the
        // id of its account), so updating in place could collide on the unique index.
        public const string ConvertBudgetsSql = """
            DELETE FROM budgets b
            WHERE NOT EXISTS (SELECT 1 FROM accounts a WHERE a.group_id = b.group_id);

            CREATE TEMP TABLE budget_accounts AS
            SELECT b.id,
                   (SELECT a.id
                    FROM accounts a
                    LEFT JOIN LATERAL (
                        SELECT COALESCE(SUM(CASE WHEN el.type = 1 THEN el.amount ELSE -el.amount END), 0) AS spent
                        FROM entry_lines el
                        JOIN entries e ON e.id = el.entry_id
                        WHERE el.account_id = a.id
                          AND e.user_id = b.user_id
                          AND NOT e.is_closing
                          AND e.date >= make_timestamptz(b.year, b.month, 1, 0, 0, 0, 'UTC')
                          AND e.date < make_timestamptz(b.year, b.month, 1, 0, 0, 0, 'UTC') + interval '1 month'
                    ) s ON true
                    WHERE a.group_id = b.group_id
                    ORDER BY s.spent DESC, a.archived, a.name, a.id
                    LIMIT 1) AS account_id
            FROM budgets b;

            UPDATE budgets b SET group_id = t.account_id FROM budget_accounts t WHERE b.id = t.id;

            DROP TABLE budget_accounts;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_budgets_account_groups_group_id",
                table: "budgets");

            migrationBuilder.DropIndex(
                name: "ix_budgets_user_id_group_id_year_month",
                table: "budgets");

            migrationBuilder.Sql(ConvertBudgetsSql);

            migrationBuilder.RenameColumn(
                name: "group_id",
                table: "budgets",
                newName: "account_id");

            migrationBuilder.RenameIndex(
                name: "ix_budgets_group_id",
                table: "budgets",
                newName: "ix_budgets_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_budgets_user_id_account_id_year_month",
                table: "budgets",
                columns: new[] { "user_id", "account_id", "year", "month" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_budgets_accounts_account_id",
                table: "budgets",
                column: "account_id",
                principalTable: "accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Back by rubro would merge the budgets of accounts that share one; restore a backup instead.
            throw new NotSupportedException("BudgetsByAccount can't be reverted: restore a backup instead.");
        }
    }
}
