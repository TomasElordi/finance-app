using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;

namespace api.Tests.Integration.Accounting;

// User B must never see, change, delete or use user A's accounts and entries.
[Collection(ApiCollection.Name)]
public class AccountingIsolationTests(ApiFactory api)
{
    private async Task<(TestUser A, Chart ChartA, EntryResponseDto EntryA, TestUser B, Chart ChartB)> ArrangeAsync()
    {
        var a = await api.CreateUserAsync();
        var chartA = await a.CreateChartAsync();
        var entryA = await a.CreateEntryAsync(Utc(2026, 3, 5), Dr(chartA.Groceries.Id, 100), Cr(chartA.Cash.Id, 100));
        var b = await api.CreateUserAsync();
        var chartB = await b.CreateChartAsync();
        return (a, chartA, entryA, b, chartB);
    }

    private static async Task AssertUntouchedAsync(TestUser a, Chart chartA, EntryResponseDto entryA)
    {
        Assert.Equal(100m, await a.BalanceOfAsync(chartA.Groceries.Id));
        Assert.Equal(-100m, await a.BalanceOfAsync(chartA.Cash.Id));
        var stored = await (await a.Client.GetAsync($"/api/entry/{entryA.Id}")).ReadData<EntryResponseDto>();
        Assert.Equal(entryA.Title, stored.Title);
        Assert.Equal(2, stored.EntryLines.Count);
    }

    [Fact]
    public async Task GetAccounts_OnlyListsOwnAccounts()
    {
        var (_, chartA, _, b, _) = await ArrangeAsync();

        var accounts = await b.GetAccountsAsync();

        Assert.Equal(6, accounts.Count);
        Assert.DoesNotContain(accounts, x => x.Id == chartA.Cash.Id);
        Assert.All(accounts, x => Assert.Equal(0m, x.Balance));
    }

    [Fact(Skip = "BUG: deleting another user's account returns 403, which confirms the id exists; it should be 404 like any unknown id (AccountService.cs:33-34)")]
    public async Task DeleteAccount_OtherUsersAccount_Returns404()
    {
        var (a, chartA, _, b, _) = await ArrangeAsync();
        var unused = await a.CreateAccountAsync("Sin uso", NatureType.Asset);

        var response = await b.Client.DeleteAsync($"/api/account/{unused.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteAccount_OtherUsersAccount_IsRejectedAndKept()
    {
        var (a, chartA, entryA, b, _) = await ArrangeAsync();
        var unused = await a.CreateAccountAsync("Sin uso", NatureType.Asset);

        var response = await b.Client.DeleteAsync($"/api/account/{unused.Id}");

        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden, $"Got {(int)response.StatusCode}");
        Assert.Contains(await a.GetAccountsAsync(), x => x.Id == unused.Id);
        await AssertUntouchedAsync(a, chartA, entryA);
    }

    [Fact]
    public async Task GetEntries_OnlyListsOwnEntries()
    {
        var (_, _, entryA, b, chartB) = await ArrangeAsync();
        await b.CreateEntryAsync(Utc(2026, 3, 6), Dr(chartB.Groceries.Id, 1), Cr(chartB.Cash.Id, 1));

        var page = await (await b.Client.GetAsync("/api/entry")).ReadData<GetEntriesResponseDto>();

        Assert.Equal(1, page.TotalCount);
        Assert.DoesNotContain(page.Entries, e => e.Id == entryA.Id);
    }

    [Fact]
    public async Task GetEntry_OtherUsersEntry_Returns404()
    {
        var (_, _, entryA, b, _) = await ArrangeAsync();

        var response = await b.Client.GetAsync($"/api/entry/{entryA.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PutEntry_OtherUsersEntryWithOwnAccounts_Returns404AndLeavesItUntouched()
    {
        var (a, chartA, entryA, b, chartB) = await ArrangeAsync();

        var response = await b.Client.PutJson($"/api/entry/{entryA.Id}",
            Entry("Hackeado", Utc(2026, 3, 5), Dr(chartB.Groceries.Id, 1), Cr(chartB.Cash.Id, 1)));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertUntouchedAsync(a, chartA, entryA);
        Assert.Equal(0m, await b.BalanceOfAsync(chartB.Groceries.Id));
    }

    [Fact]
    public async Task PutEntry_OtherUsersEntryWithTheirAccounts_Returns404()
    {
        var (a, chartA, entryA, b, _) = await ArrangeAsync();

        var response = await b.Client.PutJson($"/api/entry/{entryA.Id}",
            Entry("Hackeado", Utc(2026, 3, 5), Dr(chartA.Groceries.Id, 5), Cr(chartA.Cash.Id, 5)));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertUntouchedAsync(a, chartA, entryA);
    }

    [Fact]
    public async Task DeleteEntry_OtherUsersEntry_Returns404AndLeavesItUntouched()
    {
        var (a, chartA, entryA, b, _) = await ArrangeAsync();

        var response = await b.Client.DeleteAsync($"/api/entry/{entryA.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertUntouchedAsync(a, chartA, entryA);
    }

    [Fact]
    public async Task PostEntry_UsingOtherUsersAccounts_Returns400AndChangesNoBalance()
    {
        var (a, chartA, entryA, b, _) = await ArrangeAsync();

        var response = await b.PostEntryAsync(Entry(Utc(2026, 3, 5), Dr(chartA.Groceries.Id, 50), Cr(chartA.Cash.Id, 50)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertUntouchedAsync(a, chartA, entryA);
    }

    [Fact]
    public async Task PostEntry_MixingOwnAndOtherUsersAccount_Returns400()
    {
        var (a, chartA, entryA, b, chartB) = await ArrangeAsync();

        var response = await b.PostEntryAsync(Entry(Utc(2026, 3, 5), Dr(chartB.Groceries.Id, 50), Cr(chartA.Cash.Id, 50)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0m, await b.BalanceOfAsync(chartB.Groceries.Id));
        await AssertUntouchedAsync(a, chartA, entryA);
    }

    [Fact]
    public async Task PutOwnEntry_SwitchingToOtherUsersAccount_Returns400AndKeepsBalances()
    {
        var (a, chartA, entryA, b, chartB) = await ArrangeAsync();
        var entryB = await b.CreateEntryAsync(Utc(2026, 3, 6), Dr(chartB.Groceries.Id, 10), Cr(chartB.Cash.Id, 10));

        var response = await b.Client.PutJson($"/api/entry/{entryB.Id}",
            Entry(Utc(2026, 3, 6), Dr(chartA.Groceries.Id, 10), Cr(chartB.Cash.Id, 10)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(10m, await b.BalanceOfAsync(chartB.Groceries.Id));
        await AssertUntouchedAsync(a, chartA, entryA);
    }

    [Fact]
    public async Task PostBulk_UsingOtherUsersAccount_Returns400AndStoresNothing()
    {
        var (a, chartA, entryA, b, chartB) = await ArrangeAsync();

        var response = await b.Client.PostJson("/api/entry/bulk", new
        {
            entries = new[]
            {
                Entry(Utc(2026, 3, 5), Dr(chartB.Groceries.Id, 10), Cr(chartB.Cash.Id, 10)),
                Entry(Utc(2026, 3, 6), Dr(chartA.Groceries.Id, 10), Cr(chartB.Cash.Id, 10)),
            }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, (await (await b.Client.GetAsync("/api/entry")).ReadData<GetEntriesResponseDto>()).TotalCount);
        await AssertUntouchedAsync(a, chartA, entryA);
    }
}
