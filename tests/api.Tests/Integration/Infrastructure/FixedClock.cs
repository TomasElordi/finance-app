using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace api.Tests.Integration.Infrastructure;

// A clock stopped at a given instant, to test what "today" and "this month" mean.
public sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

public static class FixedClockExtensions
{
    // The same API and database, with the clock stopped at `now`. Dispose it after the test.
    public static WebApplicationFactory<Program> At(this ApiFactory api, DateTimeOffset now) =>
        api.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(new FixedClock(now))));

    // A client of `factory` authenticated as `user`.
    public static HttpClient ClientFor(this WebApplicationFactory<Program> factory, TestUser user)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", user.AccessToken);
        return client;
    }
}
