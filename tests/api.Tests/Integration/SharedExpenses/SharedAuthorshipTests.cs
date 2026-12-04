using System.Net;
using api.DTOs;
using api.Models;
using api.Mcp;
using api.Services;
using api.Tests.Integration.Cards;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.SharedExpenses.SharedApi;

namespace api.Tests.Integration.SharedExpenses;

// Every expense and payment in a group records which member loaded it.
[Collection(ApiCollection.Name)]
public class SharedAuthorshipTests(ApiFactory api)
{
    private static string NameOf(SharedGroupDetailDto group, Guid userId) =>
        group.Members.Single(m => m.UserId == userId).Name;

    // ---------- Expenses ----------

    [Fact]
    public async Task Expense_RecordsWhoCreatedIt_EvenIfSomeoneElsePaid()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);

        var created = await b.CreateExpense(group.Id, Expense(10m, a.Id, (a.Id, 5m), (b.Id, 5m)));

        Assert.Equal(b.Id, created.CreatedByUserId);
        Assert.Equal(NameOf(group, b.Id), created.CreatedByName);
        var listed = Assert.Single((await a.Period(group.Id, 2026, 3)).Expenses);
        Assert.Equal((b.Id, NameOf(group, b.Id)), (listed.CreatedByUserId, listed.CreatedByName));
    }

    [Fact]
    public async Task Expense_EditedByAnotherMember_KeepsTheOriginalAuthor()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        var expense = await a.CreateExpense(group.Id, Expense(10m, a.Id, (a.Id, 10m)));

        var response = await b.Client.PutJson($"/api/shared-groups/{group.Id}/expenses/{expense.Id}",
            Expense(12m, b.Id, (a.Id, 12m)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.ReadData<SharedExpenseDto>();
        Assert.Equal(a.Id, updated.CreatedByUserId);
        Assert.Equal(a.Id, Assert.Single((await b.Period(group.Id, 2026, 3)).Expenses).CreatedByUserId);
    }

    // ---------- Settlements ----------

    [Fact]
    public async Task Settlement_RecordsWhoLoadedIt_NotThePayer()
    {
        var (group, users) = await GroupWith(api, 3);
        var (a, b, c) = (users[0], users[1], users[2]);
        await a.CreateExpense(group.Id, Expense(10m, a.Id, (b.Id, 10m)));

        var created = await c.CreateSettlement(group.Id, Settlement(b.Id, a.Id, 10m));

        Assert.Equal(c.Id, created.CreatedByUserId);
        Assert.Equal(NameOf(group, c.Id), created.CreatedByName);
        var listed = Assert.Single((await a.Period(group.Id, 2026, 3)).Settlements);
        Assert.Equal((c.Id, NameOf(group, c.Id)), (listed.CreatedByUserId, listed.CreatedByName));
    }

    // The author comes from the session, never from the request body.
    [Fact]
    public async Task Settlement_AuthorInTheBody_IsIgnored()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        await a.CreateExpense(group.Id, Expense(10m, a.Id, (b.Id, 10m)));

        var response = await a.PostSettlement(group.Id, new
        {
            Date = Day,
            FromUserId = b.Id,
            ToUserId = a.Id,
            Amount = 10m,
            CreatedByUserId = b.Id,
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(a.Id, Assert.Single((await b.Period(group.Id, 2026, 3)).Settlements).CreatedByUserId);
    }

    [Fact]
    public async Task Settlement_ViaMcp_RecordsTheConnectedUser()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        await a.CreateExpense(group.Id, Expense(10m, a.Id, (b.Id, 10m)));
        using var scope = new McpToolScope(api, b.Id);
        var tools = new SharedExpenseTools(scope.Service<ISharedGroupService>(), scope.Accessor, TimeProvider.System);

        await tools.CreateSettlement(group.Id, b.Id, a.Id, 10m, Day);

        Assert.Equal(b.Id, Assert.Single((await a.Period(group.Id, 2026, 3)).Settlements).CreatedByUserId);
    }

    // Payments loaded before the author was stored have none, and still show up.
    [Fact]
    public async Task Settlement_WithoutRecordedAuthor_IsListedWithNullAuthor()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        await using (var db = api.CreateDbContext())
        {
            db.SharedSettlements.Add(new SharedSettlement
            {
                Id = Guid.NewGuid(), GroupId = group.Id, Date = Day, FromUserId = b.Id, ToUserId = a.Id, Amount = 5m,
            });
            await db.SaveChangesAsync();
        }

        var listed = Assert.Single((await a.Period(group.Id, 2026, 3)).Settlements);

        Assert.Null(listed.CreatedByUserId);
        Assert.Null(listed.CreatedByName);
    }

    // A removed member's payments still say who loaded them.
    [Fact]
    public async Task Settlement_AuthorRemovedFromGroup_StillShowsTheirName()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        await a.CreateExpense(group.Id, Expense(10m, a.Id, (b.Id, 10m)));
        await b.CreateSettlement(group.Id, Settlement(b.Id, a.Id, 10m));

        var removed = await a.Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/{b.Id}");
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);

        var listed = Assert.Single((await a.Period(group.Id, 2026, 3)).Settlements);
        Assert.Equal((b.Id, NameOf(group, b.Id)), (listed.CreatedByUserId, listed.CreatedByName));
    }
}
