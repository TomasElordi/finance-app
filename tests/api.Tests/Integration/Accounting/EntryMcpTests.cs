using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;
using static api.Tests.Integration.Accounting.McpSession;
using EntryLineInput = api.Mcp.EntryLineInput;

namespace api.Tests.Integration.Accounting;

// The MCP tools for accounts and entries (EntryTools), and parity with the REST endpoints:
// whatever REST rejects, MCP must reject too, and vice versa.
[Collection(ApiCollection.Name)]
public class EntryMcpTests(ApiFactory api)
{
    private static readonly DateTimeOffset March5 = Utc(2026, 3, 5);

    private static async Task<int> CountEntriesAsync(TestUser user) =>
        (await (await user.Client.GetAsync("/api/entry")).ReadData<GetEntriesResponseDto>()).TotalCount;

    // ---- Accounts ----

    [Fact]
    public async Task ListAccounts_ReturnsOnlyOwnAccountsWithBalances()
    {
        var a = await api.CreateUserAsync();
        var b = await api.CreateUserAsync();
        var chartA = await a.CreateChartAsync();
        await a.CreateEntryAsync(March5, Dr(chartA.Groceries.Id, 40), Cr(chartA.Cash.Id, 40));
        await b.CreateAccountAsync("Solo B", NatureType.Asset);
        using var mcp = new McpSession(api, a.Id);

        var accounts = await mcp.Entries.ListAccounts();

        Assert.Equal(6, accounts.Count);
        Assert.DoesNotContain(accounts, x => x.Name == "Solo B");
        Assert.Equal(40m, accounts.Single(x => x.Id == chartA.Groceries.Id).Balance);
    }

    [Fact]
    public async Task CreateAccount_Valid_CreatesTrimmedAccount()
    {
        var user = await api.CreateUserAsync();
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Entries.CreateAccount("  Banco  ", NatureType.Asset);

        var account = Assert.IsType<AccountResponseDto>(result);
        Assert.Equal("Banco", account.Name);
        Assert.Equal("Banco", Assert.Single(await user.GetAccountsAsync()).Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task CreateAccount_EmptyName_ReturnsValidationError(string? name)
    {
        var user = await api.CreateUserAsync();
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Entries.CreateAccount(name!, NatureType.Asset);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(result));
        Assert.Empty(await user.GetAccountsAsync());
    }

    [Fact]
    public async Task CreateAccount_NameLongerThan100_ReturnsValidationError()
    {
        var user = await api.CreateUserAsync();
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Entries.CreateAccount(new string('a', 101), NatureType.Asset);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(result));
    }

    [Fact]
    public async Task CreateAccount_DuplicateNameSameNature_ReturnsConflict()
    {
        var user = await api.CreateUserAsync();
        await user.CreateAccountAsync("Supermercado", NatureType.Expense);
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Entries.CreateAccount("SUPERMERCADO", NatureType.Expense);

        Assert.StartsWith("Conflict:", Assert.IsType<string>(result));
        Assert.Single(await user.GetAccountsAsync());
    }

    [Fact]
    public async Task CreateAccount_NameUsedByAnotherUser_IsAccepted()
    {
        var a = await api.CreateUserAsync();
        var b = await api.CreateUserAsync();
        await a.CreateAccountAsync("Caja", NatureType.Asset);
        using var mcp = new McpSession(api, b.Id);

        var result = await mcp.Entries.CreateAccount("Caja", NatureType.Asset);

        Assert.IsType<AccountResponseDto>(result);
    }

    [Fact(Skip = "BUG: REST/MCP parity - MCP create_account rejects a duplicate name but POST /api/account accepts it (EntryTools.cs:32-34 vs AccountService.cs:18-24)")]
    public async Task CreateAccount_DuplicateName_RejectedByBothRestAndMcp()
    {
        var user = await api.CreateUserAsync();
        await user.CreateAccountAsync("Caja", NatureType.Asset);
        using var mcp = new McpSession(api, user.Id);

        var viaMcp = await mcp.Entries.CreateAccount("Caja", NatureType.Asset);
        var viaRest = await user.Client.PostJson("/api/account", new { name = "Caja", nature = NatureType.Asset });

        Assert.StartsWith("Conflict:", Assert.IsType<string>(viaMcp));
        Assert.Equal(HttpStatusCode.Conflict, viaRest.StatusCode);
    }

    [Fact(Skip = "BUG: REST/MCP parity - MCP create_account trims the name but POST /api/account stores \"  Caja  \" with the spaces, so the same account can exist twice (AccountService.cs:20 vs EntryTools.cs:29)")]
    public async Task CreateAccount_NameWithSurroundingSpaces_IsTrimmedByRestToo()
    {
        var user = await api.CreateUserAsync();

        var created = await user.CreateAccountAsync("  Caja  ", NatureType.Asset);

        Assert.Equal("Caja", created.Name);
    }

    // ---- Entries ----

    [Fact]
    public async Task CreateEntry_Balanced_CreatesEntryAndUpdatesBalances()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Entries.CreateEntry("Super", March5, [Debit(chart.Groceries.Id, 80), Credit(chart.Cash.Id, 80)], "Coto");

        Assert.StartsWith("Created entry", result);
        Assert.Contains("2026-03-05", result);
        Assert.Equal(80m, await user.BalanceOfAsync(chart.Groceries.Id));
        Assert.Equal(-80m, await user.BalanceOfAsync(chart.Cash.Id));
        var entries = await mcp.Entries.ListEntries();
        var entry = Assert.Single(entries.Entries);
        Assert.Equal("Super", entry.Title);
        Assert.Equal("Coto", entry.Description);
    }

    public static TheoryData<string> InvalidEntries => new()
    {
        "unbalanced",
        "no lines",
        "zero amount",
        "negative amount",
        "unknown account",
        "empty title",
        "blank title",
        "title too long",
        "description too long",
        "too many lines",
    };

    private static (string Title, string? Description, (Guid Account, EntryLineType Type, decimal Amount)[] Lines) BuildInvalid(string scenario, Chart chart)
    {
        (Guid, EntryLineType, decimal) D(Guid id, decimal amount) => (id, EntryLineType.Debit, amount);
        (Guid, EntryLineType, decimal) C(Guid id, decimal amount) => (id, EntryLineType.Credit, amount);
        return scenario switch
        {
            "unbalanced" => ("T", null, [D(chart.Groceries.Id, 10), C(chart.Cash.Id, 9)]),
            "no lines" => ("T", null, []),
            "zero amount" => ("T", null, [D(chart.Groceries.Id, 0), C(chart.Cash.Id, 0)]),
            "negative amount" => ("T", null, [D(chart.Groceries.Id, -5), C(chart.Cash.Id, -5)]),
            "unknown account" => ("T", null, [D(Guid.NewGuid(), 5), C(chart.Cash.Id, 5)]),
            "empty title" => ("", null, [D(chart.Groceries.Id, 5), C(chart.Cash.Id, 5)]),
            "blank title" => ("   ", null, [D(chart.Groceries.Id, 5), C(chart.Cash.Id, 5)]),
            "title too long" => (new string('t', 201), null, [D(chart.Groceries.Id, 5), C(chart.Cash.Id, 5)]),
            "description too long" => ("T", new string('d', 1001), [D(chart.Groceries.Id, 5), C(chart.Cash.Id, 5)]),
            "too many lines" => ("T", null, [.. Enumerable.Range(0, 50).Select(_ => D(chart.Groceries.Id, 1)), C(chart.Cash.Id, 50)]),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
    }

    [Theory]
    [MemberData(nameof(InvalidEntries))]
    public async Task CreateEntry_InvalidInput_RejectedByBothRestAndMcp(string scenario)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var (title, description, lines) = BuildInvalid(scenario, chart);
        using var mcp = new McpSession(api, user.Id);

        var viaRest = await user.PostEntryAsync(new
        {
            title,
            description,
            date = March5,
            entryLines = lines.Select(l => new { accountId = l.Account, type = l.Type, amount = l.Amount }).ToArray()
        });
        var viaMcp = await mcp.Entries.CreateEntry(title, March5,
            lines.Select(l => new EntryLineInput { AccountId = l.Account, Type = l.Type, Amount = l.Amount }).ToList(),
            description);

        Assert.Equal(HttpStatusCode.BadRequest, viaRest.StatusCode);
        Assert.StartsWith("Validation error:", viaMcp);
        Assert.Equal(0, await CountEntriesAsync(user));
        Assert.All(await user.GetAccountsAsync(), a => Assert.Equal(0m, a.Balance));
    }

    [Fact(Skip = "BUG: REST/MCP parity - REST rejects amounts below 0.01 via [Range] on the DTO, but MCP create_entry/update_entry accept 0.001 because EntryService only checks > 0 (EntryService.cs:101, 173, 242)")]
    public async Task CreateEntry_AmountBelowOneCent_RejectedByBothRestAndMcp()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        using var mcp = new McpSession(api, user.Id);

        var viaRest = await user.PostEntryAsync(Entry(March5, Dr(chart.Groceries.Id, 0.001m), Cr(chart.Cash.Id, 0.001m)));
        var viaMcp = await mcp.Entries.CreateEntry("T", March5, [Debit(chart.Groceries.Id, 0.001m), Credit(chart.Cash.Id, 0.001m)]);

        Assert.Equal(HttpStatusCode.BadRequest, viaRest.StatusCode);
        Assert.StartsWith("Validation error:", viaMcp);
    }

    [Fact]
    public async Task CreateEntry_OtherUsersAccount_ReturnsValidationError()
    {
        var a = await api.CreateUserAsync();
        var chartA = await a.CreateChartAsync();
        var b = await api.CreateUserAsync();
        var chartB = await b.CreateChartAsync();
        using var mcp = new McpSession(api, b.Id);

        var result = await mcp.Entries.CreateEntry("T", March5, [Debit(chartA.Groceries.Id, 5), Credit(chartB.Cash.Id, 5)]);

        Assert.StartsWith("Validation error:", result);
        Assert.Equal(0m, await a.BalanceOfAsync(chartA.Groceries.Id));
        Assert.Equal(0m, await b.BalanceOfAsync(chartB.Cash.Id));
    }

    [Fact]
    public async Task ListEntries_PaginatesAndClampsLikeRest()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        for (var i = 1; i <= 3; i++)
            await user.CreateEntryAsync(Utc(2026, 3, i), Dr(chart.Groceries.Id, i), Cr(chart.Cash.Id, i));
        using var mcp = new McpSession(api, user.Id);

        var first = await mcp.Entries.ListEntries(page: 0, pageSize: 2);
        var second = await mcp.Entries.ListEntries(page: 2, pageSize: 2);
        var clamped = await mcp.Entries.ListEntries(pageSize: 1000);
        var rest = await (await user.Client.GetAsync("/api/entry?page=1&pageSize=2")).ReadData<GetEntriesResponseDto>();

        Assert.Equal(1, first.Page);
        Assert.Equal(2, first.Entries.Count);
        Assert.Equal(3, first.TotalCount);
        Assert.Single(second.Entries);
        Assert.Equal(100, clamped.PageSize);
        Assert.Equal(rest.Entries.Select(e => e.Id), first.Entries.Select(e => e.Id));
    }

    [Fact]
    public async Task ListEntries_OnlyOwnEntries()
    {
        var a = await api.CreateUserAsync();
        var chartA = await a.CreateChartAsync();
        await a.CreateEntryAsync(March5, Dr(chartA.Groceries.Id, 5), Cr(chartA.Cash.Id, 5));
        var b = await api.CreateUserAsync();
        using var mcp = new McpSession(api, b.Id);

        var page = await mcp.Entries.ListEntries();

        Assert.Equal(0, page.TotalCount);
        Assert.Empty(page.Entries);
    }

    [Fact]
    public async Task UpdateEntry_Valid_ReplacesLinesAndRebalances()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var entry = await user.CreateEntryAsync(March5, Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Entries.UpdateEntry(entry.Id, "Editado", March5, [Debit(chart.Transport.Id, 30), Credit(chart.Card.Id, 30)]);

        Assert.StartsWith("Updated entry", result);
        var balances = (await user.GetAccountsAsync()).ToDictionary(a => a.Id, a => a.Balance);
        Assert.Equal(0m, balances[chart.Groceries.Id]);
        Assert.Equal(0m, balances[chart.Cash.Id]);
        Assert.Equal(30m, balances[chart.Transport.Id]);
        Assert.Equal(30m, balances[chart.Card.Id]);
    }

    [Theory]
    [InlineData("unbalanced")]
    [InlineData("no lines")]
    [InlineData("zero amount")]
    [InlineData("unknown account")]
    [InlineData("blank title")]
    [InlineData("title too long")]
    [InlineData("description too long")]
    [InlineData("too many lines")]
    public async Task UpdateEntry_InvalidInput_RejectedByBothRestAndMcp(string scenario)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var entry = await user.CreateEntryAsync(March5, Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));
        var (title, description, lines) = BuildInvalid(scenario, chart);
        using var mcp = new McpSession(api, user.Id);

        var viaRest = await user.Client.PutJson($"/api/entry/{entry.Id}", new
        {
            title,
            description,
            date = March5,
            entryLines = lines.Select(l => new { accountId = l.Account, type = l.Type, amount = l.Amount }).ToArray()
        });
        var viaMcp = await mcp.Entries.UpdateEntry(entry.Id, title, March5,
            lines.Select(l => new EntryLineInput { AccountId = l.Account, Type = l.Type, Amount = l.Amount }).ToList(),
            description);

        Assert.Equal(HttpStatusCode.BadRequest, viaRest.StatusCode);
        Assert.StartsWith("Validation error:", viaMcp);
        Assert.Equal(100m, await user.BalanceOfAsync(chart.Groceries.Id));
    }

    [Fact]
    public async Task UpdateEntry_UnknownEntry_ReturnsNotFound()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Entries.UpdateEntry(Guid.NewGuid(), "T", March5, [Debit(chart.Groceries.Id, 1), Credit(chart.Cash.Id, 1)]);

        Assert.StartsWith("Not found:", result);
    }

    [Fact]
    public async Task UpdateEntry_OtherUsersEntry_ReturnsNotFoundAndLeavesItUntouched()
    {
        var a = await api.CreateUserAsync();
        var chartA = await a.CreateChartAsync();
        var entryA = await a.CreateEntryAsync(March5, Dr(chartA.Groceries.Id, 100), Cr(chartA.Cash.Id, 100));
        var b = await api.CreateUserAsync();
        var chartB = await b.CreateChartAsync();
        using var mcp = new McpSession(api, b.Id);

        var withOwnAccounts = await mcp.Entries.UpdateEntry(entryA.Id, "X", March5, [Debit(chartB.Groceries.Id, 1), Credit(chartB.Cash.Id, 1)]);
        var withTheirAccounts = await mcp.Entries.UpdateEntry(entryA.Id, "X", March5, [Debit(chartA.Groceries.Id, 1), Credit(chartA.Cash.Id, 1)]);

        Assert.StartsWith("Not found:", withOwnAccounts);
        Assert.StartsWith("Not found:", withTheirAccounts);
        Assert.Equal(100m, await a.BalanceOfAsync(chartA.Groceries.Id));
        var stored = await (await a.Client.GetAsync($"/api/entry/{entryA.Id}")).ReadData<EntryResponseDto>();
        Assert.Equal("Asiento de prueba", stored.Title);
    }

    [Fact]
    public async Task DeleteEntry_Own_DeletesAndRevertsBalances()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var entry = await user.CreateEntryAsync(March5, Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Entries.DeleteEntry(entry.Id);

        Assert.Equal("Entry deleted.", result);
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Groceries.Id));
        Assert.Equal(0, await CountEntriesAsync(user));
    }

    [Fact]
    public async Task DeleteEntry_UnknownOrOtherUsers_ReturnsNotFound()
    {
        var a = await api.CreateUserAsync();
        var chartA = await a.CreateChartAsync();
        var entryA = await a.CreateEntryAsync(March5, Dr(chartA.Groceries.Id, 100), Cr(chartA.Cash.Id, 100));
        var b = await api.CreateUserAsync();
        using var mcp = new McpSession(api, b.Id);

        Assert.StartsWith("Not found:", await mcp.Entries.DeleteEntry(Guid.NewGuid()));
        Assert.StartsWith("Not found:", await mcp.Entries.DeleteEntry(entryA.Id));
        Assert.Equal(1, await CountEntriesAsync(a));
        Assert.Equal(100m, await a.BalanceOfAsync(chartA.Groceries.Id));
    }

    // ---- Close month ----

    [Fact]
    public async Task CloseMonth_NoMovements_ReturnsValidationErrorLikeRest()
    {
        var user = await api.CreateUserAsync();
        await user.CreateChartAsync();
        using var mcp = new McpSession(api, user.Id);

        var viaMcp = await mcp.Entries.CloseMonth();
        var viaRest = await user.Client.PostAsync("/api/entry/close-month", null);

        Assert.StartsWith("Validation error:", viaMcp);
        Assert.Equal(HttpStatusCode.BadRequest, viaRest.StatusCode);
    }

    [Fact]
    public async Task CloseMonth_ClosesOnceThenRejectsBothPaths()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InPreviousMonth(), Dr(chart.Cash.Id, 100), Cr(chart.Salary.Id, 100));

        string first, second;
        using (var mcp = new McpSession(api, user.Id)) first = await mcp.Entries.CloseMonth();
        using (var mcp = new McpSession(api, user.Id)) second = await mcp.Entries.CloseMonth();
        var viaRest = await user.Client.PostAsync("/api/entry/close-month", null);

        Assert.StartsWith("Created closing entry", first);
        Assert.Contains("2 line(s)", first);
        Assert.StartsWith("Validation error:", second);
        Assert.Equal(HttpStatusCode.BadRequest, viaRest.StatusCode);
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Salary.Id));
    }
}
