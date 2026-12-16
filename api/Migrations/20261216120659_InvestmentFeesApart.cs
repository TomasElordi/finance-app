using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace api.Migrations
{
    /// <inheritdoc />
    public partial class InvestmentFeesApart : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "fees_usd",
                table: "investment_snapshots",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "fees_usd",
                table: "investment_holdings",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            // Recalculates the holdings that paid fees the way InvestmentService.Recalculate
            // does now: the PPC and the realized gain leave the fees out, which add up apart in
            // fees_usd. Same order of the trades (date, then created_at). Holdings without fees
            // don't change. Snapshots stay as they were: their cost already includes the fees
            // (fees_usd 0), so the total return of the past days doesn't move.
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    h record;
                    t record;
                    qty numeric;
                    cost numeric;
                    realized numeric;
                    invested numeric;
                    fees numeric;
                    basis numeric;
                BEGIN
                    FOR h IN
                        SELECT DISTINCT holding_id AS id FROM investment_trades WHERE fee_usd <> 0
                    LOOP
                        qty := 0; cost := 0; realized := 0; invested := 0; fees := 0;
                        FOR t IN
                            SELECT type, quantity, price_usd, fee_usd FROM investment_trades
                            WHERE holding_id = h.id ORDER BY date, created_at
                        LOOP
                            fees := fees + t.fee_usd;
                            IF t.type = 0 THEN
                                qty := qty + t.quantity;
                                cost := cost + t.quantity * t.price_usd;
                                invested := invested + t.quantity * t.price_usd + t.fee_usd;
                            ELSIF qty > 0 THEN
                                basis := cost / qty * t.quantity;
                                realized := realized + t.quantity * t.price_usd - basis;
                                cost := cost - basis;
                                qty := qty - t.quantity;
                            END IF;
                        END LOOP;
                        -- Rounded: numeric keeps every decimal, more than a .NET decimal holds.
                        UPDATE investment_holdings
                        SET quantity = qty,
                            average_cost_usd = round(CASE WHEN qty > 0 THEN cost / qty ELSE 0 END, 16),
                            realized_gain_usd = round(realized, 16),
                            invested_usd = round(invested, 16),
                            fees_usd = round(fees, 16)
                        WHERE id = h.id;
                    END LOOP;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "fees_usd",
                table: "investment_snapshots");

            migrationBuilder.DropColumn(
                name: "fees_usd",
                table: "investment_holdings");
        }
    }
}
