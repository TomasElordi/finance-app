using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api.Migrations
{
    /// <inheritdoc />
    public partial class AddHoldingPreviousPrice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "previous_price_ars",
                table: "investment_holdings",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "previous_price_at",
                table: "investment_holdings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "previous_usd_rate",
                table: "investment_holdings",
                type: "numeric",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "previous_price_ars",
                table: "investment_holdings");

            migrationBuilder.DropColumn(
                name: "previous_price_at",
                table: "investment_holdings");

            migrationBuilder.DropColumn(
                name: "previous_usd_rate",
                table: "investment_holdings");
        }
    }
}
