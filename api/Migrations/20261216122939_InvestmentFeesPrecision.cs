using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api.Migrations
{
    /// <inheritdoc />
    public partial class InvestmentFeesPrecision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // InvestmentFeesApart recalculated in SQL, where numeric keeps every decimal of
            // products and divisions: some values ended up with more digits than a .NET decimal
            // holds and reading the portfolio threw OverflowException. 16 decimals of a USD
            // amount is far below a cent and fits.
            migrationBuilder.Sql(RoundSql);
        }

        internal const string RoundSql = """
                UPDATE investment_holdings
                SET average_cost_usd = round(average_cost_usd, 16),
                    realized_gain_usd = round(realized_gain_usd, 16),
                    invested_usd = round(invested_usd, 16),
                    fees_usd = round(fees_usd, 16)
                WHERE scale(average_cost_usd) > 16 OR scale(realized_gain_usd) > 16
                   OR scale(invested_usd) > 16 OR scale(fees_usd) > 16;
                """;

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
