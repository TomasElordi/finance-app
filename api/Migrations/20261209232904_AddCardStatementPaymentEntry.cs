using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api.Migrations
{
    /// <inheritdoc />
    public partial class AddCardStatementPaymentEntry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "entry_id",
                table: "card_statement_payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_card_statement_payments_entry_id",
                table: "card_statement_payments",
                column: "entry_id");

            migrationBuilder.AddForeignKey(
                name: "fk_card_statement_payments_entries_entry_id",
                table: "card_statement_payments",
                column: "entry_id",
                principalTable: "entries",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_card_statement_payments_entries_entry_id",
                table: "card_statement_payments");

            migrationBuilder.DropIndex(
                name: "ix_card_statement_payments_entry_id",
                table: "card_statement_payments");

            migrationBuilder.DropColumn(
                name: "entry_id",
                table: "card_statement_payments");
        }
    }
}
