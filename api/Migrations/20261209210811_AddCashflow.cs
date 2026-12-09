using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api.Migrations
{
    /// <inheritdoc />
    public partial class AddCashflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "cash_cushion",
                table: "users",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "card_id",
                table: "card_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "expected_day",
                table: "accounts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_cash",
                table: "account_groups",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // The rubro most users already keep their wallets and cash in.
            migrationBuilder.Sql("UPDATE account_groups SET is_cash = true WHERE nature = 0 AND lower(name) = 'disponibilidades';");

            migrationBuilder.CreateTable(
                name: "cashflow_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    amount = table.Column<decimal>(type: "numeric", nullable: false),
                    type = table.Column<int>(type: "integer", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    counterpart_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    repeats = table.Column<bool>(type: "boolean", nullable: false),
                    entry_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cashflow_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_cashflow_events_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cashflow_events_accounts_counterpart_account_id",
                        column: x => x.counterpart_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cashflow_events_entries_entry_id",
                        column: x => x.entry_id,
                        principalTable: "entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_cashflow_events_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "credit_cards",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    closing_day = table.Column<int>(type: "integer", nullable: false),
                    due_day = table.Column<int>(type: "integer", nullable: false),
                    payment_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    liability_account_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_credit_cards", x => x.id);
                    table.ForeignKey(
                        name: "fk_credit_cards_accounts_liability_account_id",
                        column: x => x.liability_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_credit_cards_accounts_payment_account_id",
                        column: x => x.payment_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_credit_cards_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "card_statement_payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    card_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    month = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_card_statement_payments", x => x.id);
                    table.ForeignKey(
                        name: "fk_card_statement_payments_credit_cards_card_id",
                        column: x => x.card_id,
                        principalTable: "credit_cards",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_card_statement_payments_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_card_items_card_id",
                table: "card_items",
                column: "card_id");

            migrationBuilder.CreateIndex(
                name: "ix_card_statement_payments_card_id_year_month",
                table: "card_statement_payments",
                columns: new[] { "card_id", "year", "month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_card_statement_payments_user_id",
                table: "card_statement_payments",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_cashflow_events_account_id",
                table: "cashflow_events",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_cashflow_events_counterpart_account_id",
                table: "cashflow_events",
                column: "counterpart_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_cashflow_events_entry_id",
                table: "cashflow_events",
                column: "entry_id");

            migrationBuilder.CreateIndex(
                name: "ix_cashflow_events_user_id_date",
                table: "cashflow_events",
                columns: new[] { "user_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_credit_cards_liability_account_id",
                table: "credit_cards",
                column: "liability_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_credit_cards_payment_account_id",
                table: "credit_cards",
                column: "payment_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_credit_cards_user_id",
                table: "credit_cards",
                column: "user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_card_items_credit_cards_card_id",
                table: "card_items",
                column: "card_id",
                principalTable: "credit_cards",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            // Supabase turns RLS on for new tables (ensure_rls); enable it here too so these tables
            // never rely on that alone to be closed to Supabase's public API. Idempotent.
            migrationBuilder.Sql("ALTER TABLE credit_cards ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE cashflow_events ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE card_statement_payments ENABLE ROW LEVEL SECURITY;");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_card_items_credit_cards_card_id",
                table: "card_items");

            migrationBuilder.DropTable(
                name: "card_statement_payments");

            migrationBuilder.DropTable(
                name: "cashflow_events");

            migrationBuilder.DropTable(
                name: "credit_cards");

            migrationBuilder.DropIndex(
                name: "ix_card_items_card_id",
                table: "card_items");

            migrationBuilder.DropColumn(
                name: "cash_cushion",
                table: "users");

            migrationBuilder.DropColumn(
                name: "card_id",
                table: "card_items");

            migrationBuilder.DropColumn(
                name: "expected_day",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "is_cash",
                table: "account_groups");
        }
    }
}
