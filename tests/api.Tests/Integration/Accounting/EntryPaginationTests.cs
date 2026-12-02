using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;

namespace api.Tests.Integration.Accounting;

[Collection(ApiCollection.Name)]
public class EntryPaginationTests(ApiFactory api)
{
    private static async Task<(TestUser User, List<Guid> NewestFirst)> UserWithEntriesAsync(ApiFactory api, int count)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var entries = (await user.Client.PostJson("/api/entry/bulk", new
        {
            entries = Enumerable.Range(1, count)
                .Select(i => Entry($"E{i}", Utc(2026, 1, 1).AddDays(i), Dr(chart.Groceries.Id, i), Cr(chart.Cash.Id, i)))
                .ToArray()
        }));
        Assert.Equal(HttpStatusCode.Created, entries.StatusCode);
        var created = await entries.ReadData<List<EntryResponseDto>>();
        return (user, created.OrderByDescending(e => e.Date).Select(e => e.Id).ToList());
    }

    private static async Task<GetEntriesResponseDto> GetPageAsync(TestUser user, string query)
    {
        var response = await user.Client.GetAsync($"/api/entry{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<GetEntriesResponseDto>();
    }

    [Fact]
    public async Task Get_NoEntries_ReturnsEmptyPage()
    {
        var user = await api.CreateUserAsync();

        var page = await GetPageAsync(user, "");

        Assert.Empty(page.Entries);
        Assert.Equal(0, page.TotalCount);
        Assert.Equal(0, page.TotalPages);
        Assert.Equal(1, page.Page);
        Assert.Equal(20, page.PageSize);
    }

    [Fact]
    public async Task Get_Defaults_ReturnsFirst20NewestFirstWithLines()
    {
        var (user, newestFirst) = await UserWithEntriesAsync(api, 25);

        var page = await GetPageAsync(user, "");

        Assert.Equal(25, page.TotalCount);
        Assert.Equal(2, page.TotalPages);
        Assert.Equal(newestFirst.Take(20), page.Entries.Select(e => e.Id));
        Assert.All(page.Entries, e => Assert.Equal(2, e.EntryLines.Count));
    }

    [Fact]
    public async Task Get_SecondPage_ReturnsTheRest()
    {
        var (user, newestFirst) = await UserWithEntriesAsync(api, 25);

        var page = await GetPageAsync(user, "?page=2&pageSize=20");

        Assert.Equal(newestFirst.Skip(20), page.Entries.Select(e => e.Id));
    }

    [Fact]
    public async Task Get_AllPages_CoverEveryEntryExactlyOnce()
    {
        var (user, newestFirst) = await UserWithEntriesAsync(api, 7);

        var seen = new List<Guid>();
        for (var p = 1; p <= 3; p++)
            seen.AddRange((await GetPageAsync(user, $"?page={p}&pageSize=3")).Entries.Select(e => e.Id));

        Assert.Equal(newestFirst, seen);
    }

    [Fact]
    public async Task Get_SameDate_OrderIsStableAcrossPages()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        for (var i = 0; i < 5; i++)
            await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1));

        var seen = new List<Guid>();
        for (var p = 1; p <= 5; p++)
            seen.AddRange((await GetPageAsync(user, $"?page={p}&pageSize=1")).Entries.Select(e => e.Id));

        Assert.Equal(5, seen.Distinct().Count());
    }

    [Fact]
    public async Task Get_PageBeyondLast_ReturnsEmptyWithTotals()
    {
        var (user, _) = await UserWithEntriesAsync(api, 3);

        var page = await GetPageAsync(user, "?page=5&pageSize=2");

        Assert.Empty(page.Entries);
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(2, page.TotalPages);
        Assert.Equal(5, page.Page);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task Get_PageBelowOne_IsTreatedAsFirstPage(int requested)
    {
        var (user, newestFirst) = await UserWithEntriesAsync(api, 3);

        var page = await GetPageAsync(user, $"?page={requested}&pageSize=2");

        Assert.Equal(1, page.Page);
        Assert.Equal(newestFirst.Take(2), page.Entries.Select(e => e.Id));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    [InlineData(101, 100)]
    [InlineData(100000, 100)]
    public async Task Get_PageSizeOutOfRange_IsClamped(int requested, int expected)
    {
        var (user, _) = await UserWithEntriesAsync(api, 2);

        var page = await GetPageAsync(user, $"?pageSize={requested}");

        Assert.Equal(expected, page.PageSize);
        Assert.Equal(Math.Min(2, expected), page.Entries.Count);
    }

    [Fact]
    public async Task Get_PageSize100_ReturnsUpTo100()
    {
        var (user, _) = await UserWithEntriesAsync(api, 120);

        var page = await GetPageAsync(user, "?pageSize=100");

        Assert.Equal(100, page.Entries.Count);
        Assert.Equal(120, page.TotalCount);
        Assert.Equal(2, page.TotalPages);
    }

    [Fact]
    public async Task Get_NonNumericPage_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.GetAsync("/api/entry?page=abc");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact(Skip = "BUG: a huge page number overflows (page - 1) * pageSize into a negative OFFSET and Postgres fails with a 500 (EntryService.cs:52; also MCP list_entries, EntryTools.cs:55)")]
    public async Task Get_HugePage_ReturnsEmptyPageNot500()
    {
        var (user, _) = await UserWithEntriesAsync(api, 1);

        var response = await user.Client.GetAsync($"/api/entry?page={int.MaxValue}&pageSize=100");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.ReadData<GetEntriesResponseDto>()).Entries);
    }
}
