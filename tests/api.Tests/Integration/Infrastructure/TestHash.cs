using System.Security.Cryptography;
using System.Text;

namespace api.Tests.Integration.Infrastructure;

public static class TestHash
{
    // How the API stores refresh tokens, authorization codes and client secrets.
    public static string Sha256Hex(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
