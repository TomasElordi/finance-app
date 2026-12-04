using System.Net;
using api.Infrastructure;
using api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace api.Tests.Unit;

public class ClientAddressTests
{
    private const string Secret = "unit-secret";

    private static ClientAddress Resolver(string? secret = Secret) =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ClientIp:ForwardSecret"] = secret })
            .Build());

    private static DefaultHttpContext Request(string? remote, string? forwarded = null, string? secret = null)
    {
        var http = new DefaultHttpContext();
        if (remote is not null) http.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        if (forwarded is not null) http.Request.Headers[ClientAddress.AddressHeader] = forwarded;
        if (secret is not null) http.Request.Headers[ClientAddress.SecretHeader] = secret;
        return http;
    }

    [Theory]
    [InlineData("203.0.113.9", "203.0.113.9")]
    [InlineData("::ffff:203.0.113.9", "203.0.113.9")]
    [InlineData("2001:db8:1:2:3:4:5:6", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2:ffff:ffff:ffff:ffff", "2001:db8:1:2::/64")]
    public void Key_GroupsIpv6ByPrefixAndUnwrapsMappedIpv4(string address, string expected) =>
        Assert.Equal(expected, ClientAddress.Key(IPAddress.Parse(address)));

    [Fact]
    public void Resolve_NoHeaders_UsesConnectionAddress() =>
        Assert.Equal("198.51.100.1", Resolver().Resolve(Request("198.51.100.1")));

    [Fact]
    public void Resolve_ForwardedWithSecret_UsesForwardedAddress() =>
        Assert.Equal("203.0.113.7", Resolver().Resolve(Request("198.51.100.1", "203.0.113.7", Secret)));

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-secret")]
    [InlineData("")]
    public void Resolve_ForwardedWithoutTheRightSecret_IsIgnored(string? secret) =>
        Assert.Equal("198.51.100.1", Resolver().Resolve(Request("198.51.100.1", "203.0.113.7", secret)));

    [Fact]
    public void Resolve_SecretNotConfigured_IgnoresForwardedEvenWithEmptySecret()
    {
        var resolver = Resolver(secret: null);
        Assert.False(resolver.CanTellWebClientsApart);
        Assert.Equal("198.51.100.1", resolver.Resolve(Request("198.51.100.1", "203.0.113.7", "")));
    }

    [Fact]
    public void Resolve_ForwardedValueNotAnAddress_FallsBackToConnection() =>
        Assert.Equal("198.51.100.1", Resolver().Resolve(Request("198.51.100.1", "not-an-ip", Secret)));

    [Fact]
    public void Resolve_NoAddressAtAll_IsUnknown() =>
        Assert.Equal("unknown", Resolver().Resolve(Request(null)));

    [Fact]
    public void WindowStart_AlignsToTheWindow()
    {
        var now = new DateTime(2026, 12, 4, 10, 37, 12, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc), RequestThrottle.WindowStart(now, TimeSpan.FromHours(1)));
        Assert.Equal(new DateTime(2026, 12, 4, 10, 30, 0, DateTimeKind.Utc), RequestThrottle.WindowStart(now, TimeSpan.FromMinutes(15)));
    }
}
