using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Cards.CardApi;

namespace api.Tests.Integration.Cards;

// One user must never see or touch another user's card items or people.
[Collection(ApiCollection.Name)]
public class CardIsolationTests(ApiFactory api)
{
    [Fact]
    public async Task GetStatement_DoesNotIncludeOtherUsersItems()
    {
        var alice = await api.CreateUserAsync();
        var bob = await api.CreateUserAsync();
        await alice.CreateItem(Item(amount: 100m, installments: 3));

        var statement = await bob.Statement(2026, 3);
        var upcoming = await bob.Upcoming(2026, 2);

        Assert.Empty(statement.Items);
        Assert.Equal(0m, statement.Total);
        Assert.Empty(upcoming.Months);
    }

    [Fact]
    public async Task GetPeople_DoesNotIncludeOtherUsersPeople()
    {
        var alice = await api.CreateUserAsync();
        var bob = await api.CreateUserAsync();
        await alice.CreatePerson("Ana");

        var people = await (await bob.Client.GetAsync("/api/card/people")).ReadData<List<PersonDto>>();

        Assert.Empty(people);
    }

    [Fact]
    public async Task UpdateItem_OtherUsersItem_IsRejectedAndUnchanged()
    {
        var alice = await api.CreateUserAsync();
        var bob = await api.CreateUserAsync();
        var item = await alice.CreateItem(Item(amount: 100m));

        var response = await bob.Client.PutJson($"/api/card/items/{item.Id}", Item(amount: 1m));

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        Assert.Equal(100m, Assert.Single((await alice.Statement(2026, 3)).Items).Amount);
    }

    [Fact]
    public async Task DeleteItem_OtherUsersItem_IsRejectedAndKept()
    {
        var alice = await api.CreateUserAsync();
        var bob = await api.CreateUserAsync();
        var item = await alice.CreateItem(Item(isRecurring: true, year: 2026, month: 1));

        var full = await bob.Client.DeleteAsync($"/api/card/items/{item.Id}");
        var fromMonth = await bob.Client.DeleteAsync($"/api/card/items/{item.Id}?fromYear=2026&fromMonth=6");

        Assert.Contains(full.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        Assert.Contains(fromMonth.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        Assert.Single((await alice.Statement(2027, 1)).Items);
    }

    [Fact]
    public async Task CreateItem_WithOtherUsersPerson_Returns400()
    {
        var alice = await api.CreateUserAsync();
        var bob = await api.CreateUserAsync();
        var ana = await alice.CreatePerson("Ana");

        var response = await bob.PostItem(Item(personId: ana.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateItem_WithOtherUsersAccount_Returns400()
    {
        var alice = await api.CreateUserAsync();
        var bob = await api.CreateUserAsync();
        var account = await alice.CreateAccount();

        var response = await bob.PostItem(Item(accountId: account.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpdateItem_OwnItemPointingToOtherUsersPerson_Returns400()
    {
        var alice = await api.CreateUserAsync();
        var bob = await api.CreateUserAsync();
        var ana = await alice.CreatePerson("Ana");
        var item = await bob.CreateItem(Item());

        var response = await bob.Client.PutJson($"/api/card/items/{item.Id}", Item(personId: ana.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task DeletePerson_OtherUsersPerson_IsRejectedAndKept()
    {
        var alice = await api.CreateUserAsync();
        var bob = await api.CreateUserAsync();
        var ana = await alice.CreatePerson("Ana");

        var response = await bob.Client.DeleteAsync($"/api/card/people/{ana.Id}");

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        var people = await (await alice.Client.GetAsync("/api/card/people")).ReadData<List<PersonDto>>();
        Assert.Single(people);
    }
}
