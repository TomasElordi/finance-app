using System.Net;
using api.DTOs;
using api.Mcp;
using api.Models.Enums;
using api.Services;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Cards;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;
using static api.Tests.Integration.Cards.CardApi;

namespace api.Tests.Integration.Security;

// Enums only come in as their names. A number that isn't a member used to deserialize as a
// raw value: an entry line with "type": 5 passed the balance check as a debit and updated
// balances as a credit, leaving the books out of balance. REST rejects numbers at binding
// time; MCP tools (which build DTOs directly) are stopped by Enum.IsDefined in the services.
[Collection(ApiCollection.Name)]
public class EnumInputTests(ApiFactory api)
{
    private static readonly DateTimeOffset March5 = Utc(2026, 3, 5);

    private static async Task<int> CountEntriesAsync(TestUser user) =>
        (await (await user.Client.GetAsync("/api/entry")).ReadData<GetEntriesResponseDto>()).TotalCount;

    // ---- Entry lines ----

    public static TheoryData<object> InvalidLineTypes => new() { 5, 1, 0, "5", "1", "Debito", "" };

    [Theory]
    [MemberData(nameof(InvalidLineTypes))]
    public async Task CreateEntry_LineTypeNotAName_Returns400AndLeavesBalancesAlone(object type)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(Entry(March5,
            Cr(chart.Cash.Id, 100),
            new { accountId = chart.Groceries.Id, type, amount = 100m }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountEntriesAsync(user));
        Assert.All(await user.GetAccountsAsync(), a => Assert.Equal(0m, a.Balance));
    }

    [Fact]
    public async Task CreateEntry_LineTypeNamesInAnyCase_AreAccepted()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(Entry(March5,
            new { accountId = chart.Groceries.Id, type = "debit", amount = 40m },
            new { accountId = chart.Cash.Id, type = "CREDIT", amount = 40m }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(40m, await user.BalanceOfAsync(chart.Groceries.Id));
        Assert.Equal(-40m, await user.BalanceOfAsync(chart.Cash.Id));
    }

    [Fact]
    public async Task UpdateEntry_LineTypeAsNumber_Returns400AndKeepsTheEntry()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var entry = await user.CreateEntryAsync(March5, Dr(chart.Groceries.Id, 40), Cr(chart.Cash.Id, 40));

        var response = await user.Client.PutJson($"/api/entry/{entry.Id}", Entry(March5,
            Cr(chart.Cash.Id, 100),
            new { accountId = chart.Groceries.Id, type = 5, amount = 100m }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(40m, await user.BalanceOfAsync(chart.Groceries.Id));
        Assert.Equal(-40m, await user.BalanceOfAsync(chart.Cash.Id));
    }

    [Fact]
    public async Task BulkEntries_LineTypeAsNumber_Returns400AndCreatesNothing()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.Client.PostJson("/api/entry/bulk", new
        {
            entries = new[]
            {
                Entry(March5, Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10)),
                Entry(March5, Cr(chart.Cash.Id, 10), new { accountId = chart.Groceries.Id, type = 7, amount = 10m }),
            }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountEntriesAsync(user));
    }

    [Fact]
    public async Task McpCreateEntry_UndefinedLineType_ReturnsValidationErrorAndLeavesBalancesAlone()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Entries.CreateEntry("Raro", March5,
        [
            McpSession.Credit(chart.Cash.Id, 100),
            new EntryLineInput { AccountId = chart.Groceries.Id, Type = (EntryLineType)5, Amount = 100 },
        ]);

        Assert.StartsWith("Validation error:", result);
        Assert.Equal(0, await CountEntriesAsync(user));
        Assert.All(await user.GetAccountsAsync(), a => Assert.Equal(0m, a.Balance));
    }

    [Fact]
    public async Task McpUpdateEntry_UndefinedLineType_ReturnsValidationError()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var entry = await user.CreateEntryAsync(March5, Dr(chart.Groceries.Id, 40), Cr(chart.Cash.Id, 40));
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Entries.UpdateEntry(entry.Id, "Raro", March5,
        [
            McpSession.Credit(chart.Cash.Id, 100),
            new EntryLineInput { AccountId = chart.Groceries.Id, Type = (EntryLineType)5, Amount = 100 },
        ]);

        Assert.StartsWith("Validation error:", result);
        Assert.Equal(40m, await user.BalanceOfAsync(chart.Groceries.Id));
    }

    // ---- Accounts ----

    [Theory]
    [InlineData(2)]
    [InlineData(9)]
    public async Task CreateAccount_NatureAsNumber_Returns400(int nature)
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson("/api/account", new { name = "Caja", nature });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await user.GetAccountsAsync());
    }

    [Fact]
    public async Task CreateAccount_NatureAsName_IsAccepted()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson("/api/account", new { name = "Capital", nature = "Equity" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(NatureType.Equity, Assert.Single(await user.GetAccountsAsync()).Nature);
    }

    // ---- Card items ----

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData("5")]
    public async Task CreateCardItem_TypeNotAName_Returns400(object type)
    {
        var user = await api.CreateUserAsync();

        var response = await user.PostItem(new
        {
            Name = "Compra", Amount = 100m, Type = type, Year = 2026, Month = 3,
            Installments = 1, CurrentInstallment = 1,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(db.CardItems.Any(i => i.UserId == user.Id));
    }

    [Fact]
    public async Task McpCreateCardItem_UndefinedType_ReturnsValidationError()
    {
        var user = await api.CreateUserAsync();
        using var scope = new McpToolScope(api, user.Id);
        var tools = new CardTools(scope.Service<ICardService>(), scope.Accessor, TimeProvider.System);

        var result = await tools.CreateCardItem(2026, 3, "Compra", 100m, type: (CardItemType)5);

        Assert.StartsWith("Validation error", Assert.IsType<string>(result));
        await using var db = api.CreateDbContext();
        Assert.False(db.CardItems.Any(i => i.UserId == user.Id));
    }
}
