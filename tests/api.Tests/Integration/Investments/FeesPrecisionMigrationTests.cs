using System.Net;
using api.Migrations;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

// InvestmentFeesApart recalculated in SQL and left values with more digits than a .NET decimal
// holds, so reading the portfolio failed. InvestmentFeesPrecision rounds them.
[Collection(ApiCollection.Name)]
public class FeesPrecisionMigrationTests(ApiFactory api)
{
    [Fact]
    public async Task RoundSql_ValuesTooPreciseForDecimal_MakesThePortfolioReadableAgain()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1350, priceArs: 25_000);
        await user.TradeAsync(holding.Id, "Buy", 10, 25_000, usdRate: 1350, feeArs: 500, date: TodayAr.AddDays(-3));
        await using (var db = api.CreateDbContext())
        {
            // What the SQL recalculation produced: 31 significant digits.
            await db.Database.ExecuteSqlRawAsync("""
                UPDATE investment_holdings
                SET average_cost_usd = 1234.123456789012345678901234567,
                    realized_gain_usd = 1234.123456789012345678901234567,
                    fees_usd = 0.370370370370370370370370370370
                WHERE id = {0}
                """, holding.Id);
        }
        var broken = await user.Client.GetAsync(Base);
        Assert.Equal(HttpStatusCode.InternalServerError, broken.StatusCode);

        await using (var db = api.CreateDbContext())
            await db.Database.ExecuteSqlRawAsync(InvestmentFeesPrecision.RoundSql);

        var fixedHolding = (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single();
        Assert.Equal(1234.1234567890123457m, fixedHolding.AverageCostUsd);
        Assert.Equal(1234.1234567890123457m, fixedHolding.RealizedGainUsd);
        Assert.Equal(0.3703703703703704m, fixedHolding.FeesUsd);
    }
}
