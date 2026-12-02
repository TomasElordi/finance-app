using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;

namespace api.Tests.Integration.Accounting;

[Collection(ApiCollection.Name)]
public class BulkEntryTests(ApiFactory api)
{
    private static Task<HttpResponseMessage> PostBulkAsync(TestUser user, params object[] entries) =>
        user.Client.PostJson("/api/entry/bulk", new { entries });

    private static async Task<int> CountEntriesAsync(TestUser user) =>
        (await (await user.Client.GetAsync("/api/entry")).ReadData<GetEntriesResponseDto>()).TotalCount;

    [Fact]
    public async Task PostBulk_ValidEntries_Returns201AndAppliesAllBalances()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await PostBulkAsync(user,
            Entry("Sueldo", Utc(2026, 3, 1), Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000)),
            Entry("Super", Utc(2026, 3, 2), Dr(chart.Groceries.Id, 200), Cr(chart.Cash.Id, 200)),
            Entry("Colectivo", Utc(2026, 3, 3), Dr(chart.Transport.Id, 50), Cr(chart.Card.Id, 50)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.ReadData<List<EntryResponseDto>>();
        Assert.Equal(["Sueldo", "Super", "Colectivo"], created.Select(e => e.Title));
        Assert.Equal(3, await CountEntriesAsync(user));
        var accounts = (await user.GetAccountsAsync()).ToDictionary(a => a.Id, a => a.Balance);
        Assert.Equal(800m, accounts[chart.Cash.Id]);
        Assert.Equal(1000m, accounts[chart.Salary.Id]);
        Assert.Equal(200m, accounts[chart.Groceries.Id]);
        Assert.Equal(50m, accounts[chart.Transport.Id]);
        Assert.Equal(50m, accounts[chart.Card.Id]);
        await EntryTests.AssertStoredBalancesMatchLinesAsync(api, user);
    }

    [Fact]
    public async Task PostBulk_SameAccountInSeveralEntries_AccumulatesBalance()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        await PostBulkAsync(user,
            Entry(Utc(2026, 3, 1), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10)),
            Entry(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 20), Cr(chart.Cash.Id, 20)),
            Entry(Utc(2026, 3, 3), Dr(chart.Groceries.Id, 30), Cr(chart.Cash.Id, 30)));

        Assert.Equal(60m, await user.BalanceOfAsync(chart.Groceries.Id));
        Assert.Equal(-60m, await user.BalanceOfAsync(chart.Cash.Id));
    }

    [Fact]
    public async Task PostBulk_OneUnbalancedEntry_Returns400NamingPositionAndStoresNothing()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await PostBulkAsync(user,
            Entry(Utc(2026, 3, 1), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10)),
            Entry(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 20), Cr(chart.Cash.Id, 19)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("2", (await response.ReadApi<object>()).Message);
        Assert.Equal(0, await CountEntriesAsync(user));
        Assert.All(await user.GetAccountsAsync(), a => Assert.Equal(0m, a.Balance));
    }

    [Fact]
    public async Task PostBulk_UnknownAccountInLaterEntry_Returns400AndStoresNothing()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await PostBulkAsync(user,
            Entry(Utc(2026, 3, 1), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10)),
            Entry(Utc(2026, 3, 2), Dr(Guid.NewGuid(), 20), Cr(chart.Cash.Id, 20)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountEntriesAsync(user));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task PostBulk_NonPositiveAmount_Returns400(int amount)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await PostBulkAsync(user,
            Entry(Utc(2026, 3, 2), Dr(chart.Groceries.Id, amount), Cr(chart.Cash.Id, amount)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountEntriesAsync(user));
    }

    [Fact]
    public async Task PostBulk_EntryWithoutLines_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await PostBulkAsync(user,
            Entry(Utc(2026, 3, 1), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10)),
            Entry(Utc(2026, 3, 2)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountEntriesAsync(user));
    }

    [Fact]
    public async Task PostBulk_EmptyList_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await PostBulkAsync(user);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBulk_MissingEntries_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson("/api/entry/bulk", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBulk_InvalidTitleInOneEntry_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await PostBulkAsync(user,
            Entry(Utc(2026, 3, 1), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10)),
            Entry(new string('x', 201), Utc(2026, 3, 2), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountEntriesAsync(user));
    }

    [Fact]
    public async Task PostBulk_200Entries_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var entries = Enumerable.Range(0, 200).Select(_ => Entry(Utc(2026, 3, 1), Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1))).ToArray();

        var response = await PostBulkAsync(user, entries);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(200, await CountEntriesAsync(user));
        Assert.Equal(200m, await user.BalanceOfAsync(chart.Groceries.Id));
    }

    [Fact]
    public async Task PostBulk_MoreThan200Entries_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var entries = Enumerable.Range(0, 201).Select(_ => Entry(Utc(2026, 3, 1), Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1))).ToArray();

        var response = await PostBulkAsync(user, entries);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountEntriesAsync(user));
    }

    [Fact]
    public async Task PostBulk_EntryWithMoreThan50Lines_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var lines = Enumerable.Range(0, 50).Select(_ => Dr(chart.Groceries.Id, 1)).Append(Cr(chart.Cash.Id, 50)).ToArray();

        var response = await PostBulkAsync(user, Entry(Utc(2026, 3, 1), lines));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
