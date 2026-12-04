using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace api.Infrastructure;

// The address a request comes from, as used by the rate limits and the login throttle.
//
// On Lambda the connection address is the client's. The web frontend, though, calls the API
// from its own servers, so every web user would share a handful of addresses. The frontend
// therefore forwards the visitor's address in X-Client-Ip, and the API believes that header
// only when it comes with the shared secret (ClientIp:ForwardSecret) in X-Client-Ip-Secret.
//
// IPv6 addresses are grouped by /64: one host usually gets a whole /64, so counting single
// addresses would let it rotate through millions of them.
public sealed class ClientAddress(IConfiguration configuration)
{
    public const string AddressHeader = "X-Client-Ip";
    public const string SecretHeader = "X-Client-Ip-Secret";

    private readonly byte[]? _secret = configuration["ClientIp:ForwardSecret"] is { Length: > 0 } s
        ? Encoding.UTF8.GetBytes(s)
        : null;

    // Without the secret the API can't tell web visitors apart: the limits that would then
    // fall on every web user at once (registration, web login) stay off.
    public bool CanTellWebClientsApart => _secret is not null;

    public string Resolve(HttpContext http)
    {
        var address = Forwarded(http) ?? http.Connection.RemoteIpAddress;
        return address is null ? "unknown" : Key(address);
    }

    private IPAddress? Forwarded(HttpContext http)
    {
        if (_secret is null || !http.Request.Headers.TryGetValue(SecretHeader, out var sent))
            return null;
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(sent.ToString()), _secret))
            return null;
        return IPAddress.TryParse(http.Request.Headers[AddressHeader].ToString().Trim(), out var ip) ? ip : null;
    }

    internal static string Key(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
            return address.ToString();
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }
}
