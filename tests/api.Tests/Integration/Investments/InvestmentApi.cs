using System.Net;
using api.DTOs;
using api.Models;
using api.Tests.Integration.Infrastructure;

namespace api.Tests.Integration.Investments;

// Shortcuts to arrange an investments portfolio through the API, so each test reads as
// the scenario it checks.
public static class InvestmentApi
{
    public const string Base = "/api/investments";

    // Argentina's calendar day, the one the API validates trade and income dates against.
    public static DateOnly TodayAr => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3));

    public static async Task<InvestmentPortfolioDto> GetPortfolioAsync(this TestUser user)
    {
        var response = await user.Client.GetAsync(Base);
        return await response.ReadData<InvestmentPortfolioDto>();
    }

    public static async Task<InvestmentPortfolioDto> SetPortfolioAsync(this TestUser user, decimal usdRate, decimal targetAmountUsd = 0)
    {
        var response = await user.Client.PutJson($"{Base}/portfolio", new { targetAmountUsd, usdRate });
        return await response.ReadData<InvestmentPortfolioDto>();
    }

    public static async Task<InvestmentGroupDto> CreateGroupAsync(this TestUser user, string? name = null, bool allowFractional = false)
    {
        var response = await user.Client.PostJson($"{Base}/groups",
            new { name = name ?? $"Group {Guid.NewGuid():N}"[..20], color = "blue", allowFractional });
        return await response.ReadData<InvestmentGroupDto>();
    }

    public static Task<HttpResponseMessage> PostHoldingAsync(this TestUser user, Guid groupId, string ticker,
        decimal priceArs = 1000, decimal targetPercent = 10, string? marketSymbol = null, bool autoPrice = true,
        object? initialTrade = null) =>
        user.Client.PostJson($"{Base}/holdings",
            new { groupId, ticker, priceArs, targetPercent, marketSymbol, autoPrice, initialTrade });

    public static async Task<InvestmentHoldingDto> CreateHoldingAsync(this TestUser user, Guid groupId, string? ticker = null,
        decimal priceArs = 1000, decimal targetPercent = 10, string? marketSymbol = null, bool autoPrice = true,
        object? initialTrade = null)
    {
        var response = await user.PostHoldingAsync(groupId, ticker ?? NewTicker(), priceArs, targetPercent, marketSymbol,
            autoPrice, initialTrade);
        return await response.ReadData<InvestmentHoldingDto>();
    }

    // A user with a dollar rate, a group and one holding: the usual starting point.
    public static async Task<(InvestmentGroupDto Group, InvestmentHoldingDto Holding)> CreateGroupAndHoldingAsync(
        this TestUser user, decimal usdRate = 1000, decimal priceArs = 1000)
    {
        await user.SetPortfolioAsync(usdRate);
        var group = await user.CreateGroupAsync();
        var holding = await user.CreateHoldingAsync(group.Id, priceArs: priceArs);
        return (group, holding);
    }

    public static Task<HttpResponseMessage> PostTradeAsync(this TestUser user, Guid holdingId, string type,
        decimal quantity, decimal priceArs, decimal usdRate = 1000, decimal feeArs = 0, DateOnly? date = null) =>
        user.Client.PostJson($"{Base}/trades",
            new { holdingId, type, quantity, priceArs, usdRate, feeArs, date });

    public static async Task<InvestmentHoldingDto> TradeAsync(this TestUser user, Guid holdingId, string type,
        decimal quantity, decimal priceArs, decimal usdRate = 1000, decimal feeArs = 0, DateOnly? date = null)
    {
        var response = await user.PostTradeAsync(holdingId, type, quantity, priceArs, usdRate, feeArs, date);
        return await response.ReadData<InvestmentHoldingDto>();
    }

    public static Task<HttpResponseMessage> PostIncomeAsync(this TestUser user, Guid holdingId, decimal amount,
        string currency = "USD", decimal? usdRate = null, string type = "Dividend", DateOnly? date = null) =>
        user.Client.PostJson($"{Base}/incomes", new { holdingId, type, amount, currency, usdRate, date });

    public static async Task<InvestmentActivityDto> GetActivityAsync(this TestUser user, Guid? holdingId = null)
    {
        var url = holdingId is { } id ? $"{Base}/activity?holdingId={id}" : $"{Base}/activity";
        return await (await user.Client.GetAsync(url)).ReadData<InvestmentActivityDto>();
    }

    public static string NewTicker() => "T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    // Inserts holdings straight into the database (for limits that would take hundreds of calls).
    public static async Task AddHoldingsDirectlyAsync(ApiFactory api, Guid userId, Guid groupId, int count)
    {
        await using var db = api.CreateDbContext();
        for (var i = 0; i < count; i++)
        {
            db.InvestmentHoldings.Add(new InvestmentHolding
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                GroupId = groupId,
                Ticker = $"BULK{i}",
                TargetPercent = 0,
                PriceArs = 1,
                PriceUpdatedAt = DateTime.UtcNow,
                Quantity = 0,
                AverageCostUsd = 0,
            });
        }
        await db.SaveChangesAsync();
    }

    public static void AssertNotServerError(HttpResponseMessage response, string what) =>
        Assert.True((int)response.StatusCode < 500,
            $"{what} returned {(int)response.StatusCode} {response.StatusCode}");

    public static void AssertStatus(HttpStatusCode expected, HttpResponseMessage response) =>
        Assert.Equal(expected, response.StatusCode);
}
