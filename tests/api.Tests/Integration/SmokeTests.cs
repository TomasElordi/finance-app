using System.Net;
using api.Tests.Integration.Infrastructure;

namespace api.Tests.Integration;

[Collection(ApiCollection.Name)]
public class SmokeTests(ApiFactory api)
{
    [Fact]
    public async Task ProtectedEndpoint_WithoutToken_Returns401()
    {
        var response = await api.CreateClient().GetAsync("/api/account");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RegisteredUser_CanCallProtectedEndpoint()
    {
        var user = await api.CreateUserAsync();
        var response = await user.Client.GetAsync("/api/account");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
