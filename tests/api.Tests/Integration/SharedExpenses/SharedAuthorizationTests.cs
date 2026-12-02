using System.Net;
using System.Text;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.SharedExpenses.SharedApi;

namespace api.Tests.Integration.SharedExpenses;

// Somebody outside a group must not be able to see or change anything in it, and ids
// from one group must not reach into another. Non-members get 404 (group ids can't be
// probed); 403 would also be acceptable, never 200 or 500.
[Collection(ApiCollection.Name)]
public class SharedAuthorizationTests(ApiFactory api)
{
    private static void AssertDenied(HttpResponseMessage response, string what) =>
        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden,
            $"{what}: expected 403/404, got {(int)response.StatusCode}");

    [Fact]
    public async Task NonMember_CannotReadOrChangeAnythingInTheGroup()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        var expense = await a.CreateExpense(group.Id, Expense(100m, a.Id, (a.Id, 50m), (b.Id, 50m)));
        var settlement = await b.CreateSettlement(group.Id, Settlement(b.Id, a.Id, 10m));
        var category = group.Categories[0];
        var intruder = await api.CreateUserAsync();
        var c = intruder.Client;
        var url = $"/api/shared-groups/{group.Id}";

        AssertDenied(await c.GetAsync(url), "get group");
        AssertDenied(await c.GetAsync($"{url}/period?year=2026&month=3"), "get period");
        AssertDenied(await c.GetAsync($"{url}/trend?year=2026&month=3"), "get trend");
        AssertDenied(await c.PutJson(url, new { Name = "Hackeado" }), "rename");
        AssertDenied(await c.PostAsync($"{url}/invite-code", null), "regenerate invite code");
        AssertDenied(await c.DeleteAsync($"{url}/members/me"), "leave");
        AssertDenied(await intruder.PostExpense(group.Id, Expense(1m, a.Id, (a.Id, 1m))), "add expense paid by a member");
        AssertDenied(await intruder.PostExpense(group.Id, Expense(1m, intruder.Id, (a.Id, 1m))), "add expense paid by self");
        AssertDenied(await c.PutJson($"{url}/expenses/{expense.Id}", Expense(1m, a.Id, (a.Id, 1m))), "edit expense");
        AssertDenied(await c.DeleteAsync($"{url}/expenses/{expense.Id}"), "delete expense");
        AssertDenied(await c.PostJson($"{url}/categories", new { Name = "Intrusa" }), "add category");
        AssertDenied(await c.DeleteAsync($"{url}/categories/{category.Id}"), "delete category");
        AssertDenied(await intruder.PostSettlement(group.Id, Settlement(a.Id, b.Id, 1m)), "add settlement");
        AssertDenied(await c.DeleteAsync($"{url}/settlements/{settlement.Id}"), "delete settlement");

        // Nothing changed.
        var g = await a.GetGroup(group.Id);
        Assert.Equal("Casa", g.Name);
        Assert.Equal(group.InviteCode, g.InviteCode);
        Assert.Equal(2, g.Members.Count);
        Assert.Equal(group.Categories.Count, g.Categories.Count);
        var period = await a.Period(group.Id, 2026, 3);
        Assert.Equal(100m, Assert.Single(period.Expenses).Total);
        Assert.Single(period.Settlements);
    }

    [Fact]
    public async Task NonMember_DoesNotSeeTheGroupInTheirList()
    {
        var (_, _) = await GroupWith(api, 2);
        var intruder = await api.CreateUserAsync();

        var response = await intruder.Client.GetAsync("/api/shared-groups");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await response.ReadData<List<api.DTOs.SharedGroupSummaryDto>>());
    }

    [Fact]
    public async Task UnknownGroup_Returns404()
    {
        var user = await api.CreateUserAsync();
        var response = await user.Client.GetAsync($"/api/shared-groups/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // A member of group X tries to reach an expense/settlement/category of group Y by
    // putting Y's ids under X's route.
    [Fact]
    public async Task Member_CannotReachAnotherGroupsItemsThroughOwnGroupRoute()
    {
        var mallory = await api.CreateUserAsync();
        var own = await mallory.CreateGroup("Propio");
        var (victimGroup, victims) = await GroupWith(api, 2);
        var (a, b) = (victims[0], victims[1]);
        var expense = await a.CreateExpense(victimGroup.Id, Expense(100m, a.Id, (a.Id, 50m), (b.Id, 50m)));
        var settlement = await b.CreateSettlement(victimGroup.Id, Settlement(b.Id, a.Id, 10m));
        var category = victimGroup.Categories[0];
        var url = $"/api/shared-groups/{own.Id}";

        AssertDenied(await mallory.Client.PutJson($"{url}/expenses/{expense.Id}",
            Expense(1m, mallory.Id, (mallory.Id, 1m))), "edit expense");
        AssertDenied(await mallory.Client.DeleteAsync($"{url}/expenses/{expense.Id}"), "delete expense");
        AssertDenied(await mallory.Client.DeleteAsync($"{url}/settlements/{settlement.Id}"), "delete settlement");
        AssertDenied(await mallory.Client.DeleteAsync($"{url}/categories/{category.Id}"), "delete category");

        var g = await a.GetGroup(victimGroup.Id);
        Assert.Equal(victimGroup.Categories.Count, g.Categories.Count);
        var period = await a.Period(victimGroup.Id, 2026, 3);
        Assert.Equal(100m, Assert.Single(period.Expenses).Total);
        Assert.Single(period.Settlements);
    }

    [Fact]
    public async Task Member_CannotFileExpenseUnderAnotherGroupsCategory()
    {
        var mallory = await api.CreateUserAsync();
        var own = await mallory.CreateGroup("Propio");
        var victim = await api.CreateUserAsync();
        var victimGroup = await victim.CreateGroup();

        var response = await mallory.PostExpense(own.Id,
            Expense(1m, mallory.Id, Day, victimGroup.Categories[0].Id, "X", (mallory.Id, 1m)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Member_CannotChargeOrPayOutsiders()
    {
        var (group, users) = await GroupWith(api, 2);
        var outsider = await api.CreateUserAsync();

        var charge = await users[0].PostExpense(group.Id, Expense(10m, users[0].Id, (outsider.Id, 10m)));
        var payer = await users[0].PostExpense(group.Id, Expense(10m, outsider.Id, (users[0].Id, 10m)));
        var settle = await users[0].PostSettlement(group.Id, Settlement(outsider.Id, users[0].Id, 10m));

        Assert.Equal(HttpStatusCode.BadRequest, charge.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, payer.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, settle.StatusCode);
    }

    [Fact]
    public async Task FormerMember_LosesAccess()
    {
        var (group, users) = await GroupWith(api, 2);
        await users[1].Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/me");

        AssertDenied(await users[1].Client.GetAsync($"/api/shared-groups/{group.Id}"), "get group");
        AssertDenied(await users[1].PostExpense(group.Id, Expense(1m, users[1].Id, (users[1].Id, 1m))), "add expense");
        // And can no longer be charged in new expenses.
        var charge = await users[0].PostExpense(group.Id, Expense(1m, users[0].Id, (users[1].Id, 1m)));
        Assert.Equal(HttpStatusCode.BadRequest, charge.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/shared-groups")]
    [InlineData("POST", "/api/shared-groups")]
    [InlineData("POST", "/api/shared-groups/join")]
    [InlineData("GET", "/api/shared-groups/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/shared-groups/00000000-0000-0000-0000-000000000001/expenses")]
    [InlineData("POST", "/api/shared-groups/00000000-0000-0000-0000-000000000001/settlements")]
    public async Task SharedEndpoints_WithoutToken_Return401(string method, string url)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = method == "POST" ? new StringContent("{}", Encoding.UTF8, "application/json") : null
        };
        var response = await api.CreateClient().SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
