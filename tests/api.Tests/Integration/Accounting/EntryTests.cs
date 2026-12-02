using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Accounting.AccountingApi;

namespace api.Tests.Integration.Accounting;

[Collection(ApiCollection.Name)]
public class EntryTests(ApiFactory api)
{
    // ---- Create ----

    [Fact]
    public async Task Post_BalancedEntry_Returns201WithLinesAndLocation()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(new
        {
            title = "Compra",
            description = "Coto",
            date = Utc(2026, 3, 5),
            entryLines = new[] { Dr(chart.Groceries.Id, 150.25m), Cr(chart.Cash.Id, 150.25m) }
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var entry = await response.ReadData<EntryResponseDto>();
        Assert.Equal($"/api/entry/{entry.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal("Compra", entry.Title);
        Assert.Equal("Coto", entry.Description);
        Assert.Equal(new DateTime(2026, 3, 5, 12, 0, 0, DateTimeKind.Utc), entry.Date.ToUniversalTime());
        Assert.Equal(2, entry.EntryLines.Count);
        Assert.Contains(entry.EntryLines, l => l.AccountId == chart.Groceries.Id && l.Type == EntryLineType.Debit && l.Amount == 150.25m);
        Assert.Contains(entry.EntryLines, l => l.AccountId == chart.Cash.Id && l.Type == EntryLineType.Credit && l.Amount == 150.25m);
    }

    [Fact]
    public async Task Post_DateWithOffset_IsStoredInUtc()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        // 23:30 in Buenos Aires (-03:00) is 02:30 UTC of the next day.
        var entry = await user.CreateEntryAsync(new DateTimeOffset(2026, 3, 31, 23, 30, 0, TimeSpan.FromHours(-3)),
            Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10));

        Assert.Equal(new DateTime(2026, 4, 1, 2, 30, 0, DateTimeKind.Utc), entry.Date.ToUniversalTime());
    }

    [Fact]
    public async Task Post_UpdatesBalancesByNature()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        // Salary paid in cash, groceries on the card, part of the card paid in cash.
        await user.CreateEntryAsync(Utc(2026, 3, 1), Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000));
        await user.CreateEntryAsync(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 300), Cr(chart.Card.Id, 300));
        await user.CreateEntryAsync(Utc(2026, 3, 3), Dr(chart.Card.Id, 100), Cr(chart.Cash.Id, 100));

        var accounts = (await user.GetAccountsAsync()).ToDictionary(a => a.Id, a => a.Balance);
        Assert.Equal(900m, accounts[chart.Cash.Id]);       // asset: debit +, credit -
        Assert.Equal(200m, accounts[chart.Card.Id]);       // liability: credit +, debit -
        Assert.Equal(1000m, accounts[chart.Salary.Id]);    // income: credit +
        Assert.Equal(300m, accounts[chart.Groceries.Id]);  // expense: debit +
        Assert.Equal(0m, accounts[chart.Transport.Id]);
    }

    [Fact]
    public async Task Post_EquityContribution_IncreasesEquityOnCredit()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        await user.CreateEntryAsync(Utc(2026, 1, 1), Dr(chart.Cash.Id, 5000), Cr(chart.Capital.Id, 5000));

        Assert.Equal(5000m, await user.BalanceOfAsync(chart.Capital.Id));
        Assert.Equal(5000m, await user.BalanceOfAsync(chart.Cash.Id));
    }

    [Fact]
    public async Task Post_CompoundEntryWithManyLines_Balances()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        await user.CreateEntryAsync(Utc(2026, 3, 5),
            Dr(chart.Groceries.Id, 70.10m), Dr(chart.Transport.Id, 29.90m),
            Cr(chart.Cash.Id, 40m), Cr(chart.Card.Id, 60m));

        var accounts = (await user.GetAccountsAsync()).ToDictionary(a => a.Id, a => a.Balance);
        Assert.Equal(70.10m, accounts[chart.Groceries.Id]);
        Assert.Equal(29.90m, accounts[chart.Transport.Id]);
        Assert.Equal(-40m, accounts[chart.Cash.Id]);
        Assert.Equal(60m, accounts[chart.Card.Id]);
    }

    [Fact]
    public async Task Post_SameAccountOnBothSides_IsAcceptedAndNetsToZero()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Cash.Id, 10), Cr(chart.Cash.Id, 10));

        Assert.Equal(0m, await user.BalanceOfAsync(chart.Cash.Id));
    }

    [Fact]
    public async Task Post_DecimalAmounts_AreStoredExactly()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 0.01m), Dr(chart.Groceries.Id, 0.02m), Cr(chart.Cash.Id, 0.03m));

        Assert.Equal(0.03m, await user.BalanceOfAsync(chart.Groceries.Id));
    }

    [Fact]
    public async Task Post_LargeAmount_IsStoredExactly()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Cash.Id, 9_999_999_999.99m), Cr(chart.Capital.Id, 9_999_999_999.99m));

        Assert.Equal(9_999_999_999.99m, await user.BalanceOfAsync(chart.Cash.Id));
    }

    [Fact]
    public async Task Post_DebitsDifferentFromCredits_Returns400AndChangesNothing()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(Entry(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 99.99m)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False((await response.ReadApi<EntryResponseDto>()).Success);
        Assert.All(await user.GetAccountsAsync(), a => Assert.Equal(0m, a.Balance));
        await AssertNoEntriesAsync(user);
    }

    [Fact]
    public async Task Post_OnlyDebits_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(Entry(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 100)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNoEntriesAsync(user);
    }

    [Fact]
    public async Task Post_NoLines_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.PostEntryAsync(Entry(Utc(2026, 3, 5)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNoEntriesAsync(user);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(0.001)]
    public async Task Post_AmountZeroNegativeOrBelowOneCent_Returns400(double amount)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var value = (decimal)amount;

        var response = await user.PostEntryAsync(Entry(Utc(2026, 3, 5), Dr(chart.Groceries.Id, value), Cr(chart.Cash.Id, value)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNoEntriesAsync(user);
    }

    [Fact]
    public async Task Post_NegativeLinesThatBalance_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        // A negative debit "balancing" a negative credit would flip the meaning of the lines.
        var response = await user.PostEntryAsync(Entry(Utc(2026, 3, 5),
            Dr(chart.Groceries.Id, 100), Dr(chart.Transport.Id, -50), Cr(chart.Cash.Id, 50)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNoEntriesAsync(user);
    }

    [Fact(Skip = "BUG: amounts with more than 2 decimals (e.g. 10.005) are accepted and stored as-is; only the 0.01 minimum is checked (EntryLineRequestDto.cs:12, EntryService.cs:101)")]
    public async Task Post_AmountWithMoreThanTwoDecimals_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(Entry(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 10.005m), Cr(chart.Cash.Id, 10.005m)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_UnknownAccount_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(Entry(Utc(2026, 3, 5), Dr(Guid.NewGuid(), 100), Cr(chart.Cash.Id, 100)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Cash.Id));
    }

    [Fact]
    public async Task Post_EmptyGuidAccount_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(Entry(Utc(2026, 3, 5), Dr(Guid.Empty, 100), Cr(chart.Cash.Id, 100)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task Post_EmptyTitle_Returns400(string? title)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(Entry(title!, Utc(2026, 3, 5), Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_TitleBoundaries_200AcceptedAnd201Rejected()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var ok = await user.PostEntryAsync(Entry(new string('t', 200), Utc(2026, 3, 5), Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1)));
        var tooLong = await user.PostEntryAsync(Entry(new string('t', 201), Utc(2026, 3, 5), Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1)));

        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task Post_DescriptionLongerThan1000_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(new
        {
            title = "Compra",
            description = new string('d', 1001),
            date = Utc(2026, 3, 5),
            entryLines = new[] { Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1) }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_MissingDate_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(new
        {
            title = "Compra",
            entryLines = new[] { Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1) }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_InvalidDateString_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(new
        {
            title = "Compra",
            date = "2026-02-30",
            entryLines = new[] { Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1) }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact(Skip = "BUG: entries dated outside 2000-2100 (e.g. 0001-01-01) are accepted, although every report and budget endpoint rejects those periods, so the entry can never be reported on its own month (EntryService.cs:92, no date validation)")]
    public async Task Post_DateOutsideSupportedRange_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(Entry(new DateTimeOffset(1, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_UnknownLineType_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.PostEntryAsync(Entry(Utc(2026, 3, 5),
            new { accountId = chart.Groceries.Id, type = "Sideways", amount = 1m }, Cr(chart.Cash.Id, 1)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_FiftyLines_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var lines = Enumerable.Range(0, 49).Select(_ => Dr(chart.Groceries.Id, 1)).Append(Cr(chart.Cash.Id, 49)).ToArray();

        var entry = await user.CreateEntryAsync(Utc(2026, 3, 5), lines);

        Assert.Equal(50, entry.EntryLines.Count);
        Assert.Equal(49m, await user.BalanceOfAsync(chart.Groceries.Id));
    }

    [Fact]
    public async Task Post_MoreThanFiftyLines_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var lines = Enumerable.Range(0, 50).Select(_ => Dr(chart.Groceries.Id, 1)).Append(Cr(chart.Cash.Id, 50)).ToArray();

        var response = await user.PostEntryAsync(Entry(Utc(2026, 3, 5), lines));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNoEntriesAsync(user);
    }

    [Fact]
    public async Task Post_ConcurrentEntriesOnSameAccount_FinalBalanceMatchesStoredEntries()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            user.PostEntryAsync(Entry(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10)))));

        // Each request either went through or lost the optimistic-concurrency race (409); never a 500.
        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict,
            $"Got {(int)r.StatusCode}"));
        var created = responses.Count(r => r.StatusCode == HttpStatusCode.Created);
        Assert.True(created >= 1);
        Assert.Equal(created * 10m, await user.BalanceOfAsync(chart.Groceries.Id));
        Assert.Equal(-created * 10m, await user.BalanceOfAsync(chart.Cash.Id));
        await AssertStoredBalancesMatchLinesAsync(user);
    }

    // ---- Read ----

    [Fact]
    public async Task GetById_OwnEntry_ReturnsItWithLines()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var created = await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10));

        var response = await user.Client.GetAsync($"/api/entry/{created.Id}");

        var entry = await response.ReadData<EntryResponseDto>();
        Assert.Equal(created.Id, entry.Id);
        Assert.Equal(2, entry.EntryLines.Count);
    }

    [Fact]
    public async Task GetById_UnknownEntry_Returns404()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.GetAsync($"/api/entry/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- Update ----

    [Fact]
    public async Task Put_ReplacesFieldsAndLines()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var created = await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10));

        var response = await user.Client.PutJson($"/api/entry/{created.Id}", new
        {
            title = "Editado",
            description = "nuevo",
            date = Utc(2026, 4, 1),
            entryLines = new[] { Dr(chart.Transport.Id, 25), Cr(chart.Card.Id, 25) }
        });

        var updated = await response.ReadData<EntryResponseDto>();
        Assert.Equal(created.Id, updated.Id);
        var stored = await (await user.Client.GetAsync($"/api/entry/{created.Id}")).ReadData<EntryResponseDto>();
        Assert.Equal("Editado", stored.Title);
        Assert.Equal("nuevo", stored.Description);
        Assert.Equal(new DateTime(2026, 4, 1, 12, 0, 0, DateTimeKind.Utc), stored.Date.ToUniversalTime());
        Assert.Equal(2, stored.EntryLines.Count);
        Assert.DoesNotContain(stored.EntryLines, l => l.AccountId == chart.Groceries.Id || l.AccountId == chart.Cash.Id);
    }

    [Fact]
    public async Task Put_RevertsOldLinesAndAppliesNewOnes()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 3, 1), Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000));
        var created = await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));

        await user.Client.PutJson($"/api/entry/{created.Id}",
            Entry(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 40), Dr(chart.Transport.Id, 20), Cr(chart.Card.Id, 60)));

        var accounts = (await user.GetAccountsAsync()).ToDictionary(a => a.Id, a => a.Balance);
        Assert.Equal(1000m, accounts[chart.Cash.Id]);
        Assert.Equal(40m, accounts[chart.Groceries.Id]);
        Assert.Equal(20m, accounts[chart.Transport.Id]);
        Assert.Equal(60m, accounts[chart.Card.Id]);
        Assert.Equal(1000m, accounts[chart.Salary.Id]);
        await AssertStoredBalancesMatchLinesAsync(user);
    }

    [Fact]
    public async Task Put_SameLinesTwice_IsIdempotent()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var created = await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));
        var body = Entry(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 70), Cr(chart.Cash.Id, 70));

        await user.Client.PutJson($"/api/entry/{created.Id}", body);
        await user.Client.PutJson($"/api/entry/{created.Id}", body);

        Assert.Equal(70m, await user.BalanceOfAsync(chart.Groceries.Id));
        Assert.Equal(-70m, await user.BalanceOfAsync(chart.Cash.Id));
    }

    [Fact]
    public async Task Put_Unbalanced_Returns400AndKeepsEntryAndBalances()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var created = await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));

        var response = await user.Client.PutJson($"/api/entry/{created.Id}",
            Entry("Editado", Utc(2026, 3, 5), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 90)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var stored = await (await user.Client.GetAsync($"/api/entry/{created.Id}")).ReadData<EntryResponseDto>();
        Assert.Equal("Asiento de prueba", stored.Title);
        Assert.Contains(stored.EntryLines, l => l.AccountId == chart.Cash.Id && l.Amount == 100);
        Assert.Equal(100m, await user.BalanceOfAsync(chart.Groceries.Id));
    }

    [Fact]
    public async Task Put_NoLines_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var created = await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));

        var response = await user.Client.PutJson($"/api/entry/{created.Id}", Entry(Utc(2026, 3, 5)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(100m, await user.BalanceOfAsync(chart.Groceries.Id));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Put_NonPositiveAmount_Returns400(int amount)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var created = await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));

        var response = await user.Client.PutJson($"/api/entry/{created.Id}",
            Entry(Utc(2026, 3, 5), Dr(chart.Groceries.Id, amount), Cr(chart.Cash.Id, amount)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(100m, await user.BalanceOfAsync(chart.Groceries.Id));
    }

    [Fact]
    public async Task Put_UnknownAccount_Returns400AndKeepsBalances()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var created = await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));

        var response = await user.Client.PutJson($"/api/entry/{created.Id}",
            Entry(Utc(2026, 3, 5), Dr(Guid.NewGuid(), 100), Cr(chart.Cash.Id, 100)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(100m, await user.BalanceOfAsync(chart.Groceries.Id));
    }

    [Fact]
    public async Task Put_UnknownEntry_Returns404()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.Client.PutJson($"/api/entry/{Guid.NewGuid()}",
            Entry(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1)));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Put_TitleTooLong_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var created = await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1));

        var response = await user.Client.PutJson($"/api/entry/{created.Id}",
            Entry(new string('t', 201), Utc(2026, 3, 5), Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Delete ----

    [Fact]
    public async Task Delete_OwnEntry_Returns204AndRevertsBalances()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 3, 1), Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000));
        var created = await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));

        var response = await user.Client.DeleteAsync($"/api/entry/{created.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await user.Client.GetAsync($"/api/entry/{created.Id}")).StatusCode);
        Assert.Equal(1000m, await user.BalanceOfAsync(chart.Cash.Id));
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Groceries.Id));
        await using var db = api.CreateDbContext();
        Assert.False(await db.EntryLines.AnyAsync(l => l.EntryId == created.Id));
    }

    [Fact]
    public async Task Delete_Twice_SecondReturns404AndDoesNotRevertAgain()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 3, 1), Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000));
        var created = await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));
        await user.Client.DeleteAsync($"/api/entry/{created.Id}");

        var response = await user.Client.DeleteAsync($"/api/entry/{created.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(1000m, await user.BalanceOfAsync(chart.Cash.Id));
    }

    [Fact]
    public async Task CreateUpdateDelete_Sequence_StoredBalancesAlwaysMatchLines()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var e1 = await user.CreateEntryAsync(Utc(2026, 3, 1), Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000));
        var e2 = await user.CreateEntryAsync(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 120), Cr(chart.Card.Id, 120));
        var e3 = await user.CreateEntryAsync(Utc(2026, 3, 3), Dr(chart.Transport.Id, 30), Cr(chart.Cash.Id, 30));
        await AssertStoredBalancesMatchLinesAsync(user);

        await user.Client.PutJson($"/api/entry/{e2.Id}", Entry(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 80), Cr(chart.Cash.Id, 80)));
        await AssertStoredBalancesMatchLinesAsync(user);

        await user.Client.DeleteAsync($"/api/entry/{e1.Id}");
        await AssertStoredBalancesMatchLinesAsync(user);

        await user.Client.PutJson($"/api/entry/{e3.Id}", Entry(Utc(2026, 3, 3), Dr(chart.Transport.Id, 45), Cr(chart.Card.Id, 45)));
        await AssertStoredBalancesMatchLinesAsync(user);

        var accounts = (await user.GetAccountsAsync()).ToDictionary(a => a.Id, a => a.Balance);
        Assert.Equal(-80m, accounts[chart.Cash.Id]);
        Assert.Equal(45m, accounts[chart.Card.Id]);
        Assert.Equal(0m, accounts[chart.Salary.Id]);
        Assert.Equal(80m, accounts[chart.Groceries.Id]);
        Assert.Equal(45m, accounts[chart.Transport.Id]);
    }

    [Fact]
    public async Task Endpoints_WithoutToken_Return401()
    {
        var anonymous = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/entry")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/entry/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostJson("/api/entry", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostJson("/api/entry/bulk", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostJson("/api/entry/close-month", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutJson($"/api/entry/{Guid.NewGuid()}", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync($"/api/entry/{Guid.NewGuid()}")).StatusCode);
    }

    private async Task AssertNoEntriesAsync(TestUser user)
    {
        var page = await (await user.Client.GetAsync("/api/entry")).ReadData<GetEntriesResponseDto>();
        Assert.Equal(0, page.TotalCount);
    }

    // The stored Balance of every account equals the balance recomputed from its entry lines.
    internal static async Task AssertStoredBalancesMatchLinesAsync(ApiFactory api, TestUser user)
    {
        await using var db = api.CreateDbContext();
        var accounts = await db.Accounts.Where(a => a.UserId == user.Id).ToListAsync();
        var lines = await db.EntryLines.Where(l => l.Entry.UserId == user.Id).ToListAsync();
        foreach (var account in accounts)
        {
            var debitNormal = account.Nature is NatureType.Asset or NatureType.Expense;
            var expected = lines.Where(l => l.AccountId == account.Id)
                .Sum(l => (l.Type == EntryLineType.Debit) == debitNormal ? l.Amount : -l.Amount);
            Assert.True(expected == account.Balance, $"{account.Name}: stored {account.Balance}, lines say {expected}");
        }
    }

    private Task AssertStoredBalancesMatchLinesAsync(TestUser user) => AssertStoredBalancesMatchLinesAsync(api, user);
}
