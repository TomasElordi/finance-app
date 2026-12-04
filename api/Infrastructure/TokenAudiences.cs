namespace api.Infrastructure;

// Access tokens are issued for one audience each, so a token can't be replayed against the
// other surface: the web app's tokens (Jwt:Audience) only work on the REST API, and the
// tokens issued through OAuth to MCP clients only work on /mcp. Both are told apart by
// their aud and by the client_id claim, which only MCP tokens carry.
public static class TokenAudiences
{
    public const string WebScheme = "Web";
    public const string McpScheme = "Mcp";
    public const string McpPolicy = "Mcp";
    public const string McpPath = "/mcp";

    public static string Web(IConfiguration configuration) => configuration["Jwt:Audience"]!;

    // The canonical URI of the MCP resource (RFC 8707, MCP authorization spec), which is also
    // what the protected resource metadata advertises. Jwt:McpAudience overrides it; without
    // a configured OAuth issuer (a first deploy), a fixed value derived from the web audience.
    public static string Mcp(IConfiguration configuration)
    {
        var configured = configuration["Jwt:McpAudience"];
        if (!string.IsNullOrEmpty(configured)) return configured;
        var issuer = configuration["OAuth:Issuer"];
        return string.IsNullOrEmpty(issuer)
            ? $"{Web(configuration)}-mcp"
            : issuer.TrimEnd('/') + McpPath;
    }
}
