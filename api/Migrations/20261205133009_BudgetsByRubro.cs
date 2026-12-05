using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api.Migrations
{
    /// <inheritdoc />
    public partial class BudgetsByRubro : Migration
    {
        /// <inheritdoc />
        // Each budget moves from its account to the account's rubro. Budgets of accounts that
        // ended up in the same rubro and month become one row with their sum (the same as
        // merging rubros does). Computed first, because the unique index is dropped meanwhile.
        public const string ConvertBudgetsSql = """
            CREATE TEMP TABLE budget_rubros AS
            SELECT b.id, a.group_id,
                   SUM(b.amount) OVER (PARTITION BY b.user_id, a.group_id, b.year, b.month) AS total,
                   ROW_NUMBER() OVER (PARTITION BY b.user_id, a.group_id, b.year, b.month ORDER BY b.id) AS rn
            FROM budgets b
            JOIN accounts a ON a.id = b.account_id;

            DELETE FROM budgets b USING budget_rubros r WHERE b.id = r.id AND r.rn > 1;
            UPDATE budgets b SET account_id = r.group_id, amount = r.total FROM budget_rubros r WHERE b.id = r.id;

            DROP TABLE budget_rubros;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Accounts that old code created during the previous deploy, without a rubro.
            migrationBuilder.Sql(AddAccountGroups.BackfillSql);

            // Supabase's ensure_rls trigger already did this when account_groups was created; stated
            // here too (it's idempotent) so the table never relies on that alone to be closed to
            // Supabase's public API. Here and not in AddAccountGroups, which production already ran.
            migrationBuilder.Sql("ALTER TABLE account_groups ENABLE ROW LEVEL SECURITY;");

            migrationBuilder.AlterColumn<Guid>(
                name: "group_id",
                table: "accounts",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.DropForeignKey(
                name: "fk_budgets_accounts_account_id",
                table: "budgets");

            migrationBuilder.DropIndex(
                name: "ix_budgets_user_id_account_id_year_month",
                table: "budgets");

            migrationBuilder.Sql(ConvertBudgetsSql);

            migrationBuilder.RenameColumn(
                name: "account_id",
                table: "budgets",
                newName: "group_id");

            migrationBuilder.RenameIndex(
                name: "ix_budgets_account_id",
                table: "budgets",
                newName: "ix_budgets_group_id");

            migrationBuilder.CreateIndex(
                name: "ix_budgets_user_id_group_id_year_month",
                table: "budgets",
                columns: new[] { "user_id", "group_id", "year", "month" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_budgets_account_groups_group_id",
                table: "budgets",
                column: "group_id",
                principalTable: "account_groups",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A rubro's budget can't be split back among its accounts.
            throw new NotSupportedException("BudgetsByRubro can't be reverted: restore a backup instead.");
        }
    }
}
