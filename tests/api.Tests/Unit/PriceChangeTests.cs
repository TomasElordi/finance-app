using api.DTOs;
using api.Models;
using api.Services;

namespace api.Tests;

// The previous price kept by InvestmentService.SetPrice and the totals built from it.
public class PriceChangeTests
{
    // 15:00 UTC is 12:00 in Argentina, so these dates are the same calendar day there.
    private static readonly DateTime Day1 = new(2026, 11, 28, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Day2 = new(2026, 11, 30, 15, 0, 0, DateTimeKind.Utc);

    private static InvestmentHolding Holding(decimal priceArs, DateTime updatedAt) => new()
    {
        Id = Guid.NewGuid(),
        UserId = Guid.NewGuid(),
        GroupId = Guid.NewGuid(),
        Ticker = "GLD",
        TargetPercent = 10,
        PriceArs = priceArs,
        PriceUpdatedAt = updatedAt,
        Quantity = 0,
        AverageCostUsd = 0,
    };

    [Fact]
    public void NewDay_KeepsTheReplacedPriceAsPrevious()
    {
        var h = Holding(1000, Day1);

        InvestmentService.SetPrice(h, 1100, 1200, Day2);

        Assert.Equal(1100, h.PriceArs);
        Assert.Equal(Day2, h.PriceUpdatedAt);
        Assert.Equal(1000, h.PreviousPriceArs);
        Assert.Equal(1200, h.PreviousUsdRate);
        Assert.Equal(Day1, h.PreviousPriceAt);
    }

    [Fact]
    public void SameDay_KeepsComparingAgainstTheEarlierDay()
    {
        var h = Holding(1000, Day1);
        InvestmentService.SetPrice(h, 1100, 1200, Day2);

        InvestmentService.SetPrice(h, 1150, 1210, Day2.AddHours(2));

        Assert.Equal(1150, h.PriceArs);
        Assert.Equal(1000, h.PreviousPriceArs);
        Assert.Equal(1200, h.PreviousUsdRate);
        Assert.Equal(Day1, h.PreviousPriceAt);
    }

    [Fact]
    public void SameDay_WithoutPrevious_UsesTodaysPrice()
    {
        // Prices already fetched today before there was a previous one: comparing against
        // them beats showing nothing until tomorrow.
        var h = Holding(1000, Day2);

        InvestmentService.SetPrice(h, 1100, 1200, Day2.AddHours(1));

        Assert.Equal(1000, h.PreviousPriceArs);
        Assert.Equal(1200, h.PreviousUsdRate);
        Assert.Equal(Day2, h.PreviousPriceAt);
    }

    [Fact]
    public void ArgentinaDay_DecidesNotUtc()
    {
        // 23:00 in Argentina on the 29th is already the 30th in UTC.
        var lateNight = new DateTime(2026, 11, 30, 2, 0, 0, DateTimeKind.Utc);
        var h = Holding(1000, lateNight);

        InvestmentService.SetPrice(h, 1100, 1200, Day2);

        Assert.Equal(1000, h.PreviousPriceArs);
    }

    [Fact]
    public void NoRate_LeavesPreviousRateEmpty()
    {
        var h = Holding(1000, Day1);

        InvestmentService.SetPrice(h, 1100, 0, Day2);

        Assert.Equal(1000, h.PreviousPriceArs);
        Assert.Null(h.PreviousUsdRate);
    }

    private static InvestmentHoldingDto Dto(decimal quantity, decimal? previousUsd, decimal? changeUsd) => new()
    {
        Id = Guid.NewGuid(),
        GroupId = Guid.Empty,
        Ticker = "X",
        MarketSymbol = null,
        AutoPrice = true,
        Archived = false,
        ArchivedAt = null,
        TargetPercent = 0,
        TargetAmountUsd = 0,
        Quantity = quantity,
        AverageCostUsd = 0,
        PriceArs = 0,
        PriceUsd = 0,
        PriceUpdatedAt = Day2,
        PreviousPriceUsd = previousUsd,
        PriceChangeUsd = changeUsd,
        ValueUsd = 0,
        ActualPercent = 0,
        CostUsd = 0,
        GainUsd = 0,
        GainPercent = 0,
        RealizedGainUsd = 0,
        IncomeUsd = 0,
        InvestedUsd = 0,
        FeesUsd = 0,
        TotalReturnUsd = 0,
        TotalReturnPercent = 0,
    };

    [Fact]
    public void Total_IsOverThePreviousValueOfHoldingsThatMoved()
    {
        // 10 units at 100 -> 110 (+100); 5 units at 200 -> 190 (-50); one without previous.
        var (usd, pct) = InvestmentService.PriceChange(
        [
            Dto(10, 100, 100),
            Dto(5, 200, -50),
            Dto(3, null, null),
        ]);

        Assert.Equal(50, usd);
        Assert.Equal(2.5m, pct); // 50 over 2000
    }

    [Fact]
    public void Total_IsNullWhenNothingHasAPreviousPrice()
    {
        var (usd, pct) = InvestmentService.PriceChange([Dto(3, null, null), Dto(0, 100, 0)]);

        Assert.Null(usd);
        Assert.Null(pct);
    }
}
