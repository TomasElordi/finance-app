using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Cards.CardApi;

namespace api.Tests.Integration.Cards;

[Collection(ApiCollection.Name)]
public class CardPeopleTests(ApiFactory api)
{
    [Fact]
    public async Task CreatePerson_TrimsNameAndListsAlphabetically()
    {
        var user = await api.CreateUserAsync();
        await user.CreatePerson("  Zoe ");
        await user.CreatePerson("Ana");

        var response = await user.Client.GetAsync("/api/card/people");
        var people = await response.ReadData<List<PersonDto>>();

        Assert.Equal(["Ana", "Zoe"], people.Select(p => p.Name).ToList());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Yo")]
    [InlineData("yo")]
    public async Task CreatePerson_InvalidName_Returns400(string name)
    {
        var user = await api.CreateUserAsync();
        var response = await user.Client.PostJson("/api/card/people", new { Name = name });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreatePerson_NameTooLong_Returns400()
    {
        var user = await api.CreateUserAsync();
        var response = await user.Client.PostJson("/api/card/people", new { Name = new string('a', 101) });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreatePerson_DuplicateIgnoringCase_Returns409()
    {
        var user = await api.CreateUserAsync();
        await user.CreatePerson("Ana");

        var response = await user.Client.PostJson("/api/card/people", new { Name = "ANA" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task CreatePerson_SameNameAsAnotherUsersPerson_IsAllowed()
    {
        var alice = await api.CreateUserAsync();
        var bob = await api.CreateUserAsync();
        await alice.CreatePerson("Ana");

        var person = await bob.CreatePerson("Ana");

        Assert.Equal("Ana", person.Name);
    }

    [Fact]
    public async Task DeletePerson_WithoutItems_Removes()
    {
        var user = await api.CreateUserAsync();
        var person = await user.CreatePerson("Ana");

        var response = await user.Client.DeleteAsync($"/api/card/people/{person.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var people = await (await user.Client.GetAsync("/api/card/people")).ReadData<List<PersonDto>>();
        Assert.Empty(people);
    }

    [Fact]
    public async Task DeletePerson_WithItems_Returns409()
    {
        var user = await api.CreateUserAsync();
        var person = await user.CreatePerson("Ana");
        await user.CreateItem(Item(personId: person.Id));

        var response = await user.Client.DeleteAsync($"/api/card/people/{person.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task DeletePerson_Unknown_Returns404()
    {
        var user = await api.CreateUserAsync();
        var response = await user.Client.DeleteAsync($"/api/card/people/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
