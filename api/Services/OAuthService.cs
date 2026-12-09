using System.Security.Cryptography;
using System.Text;
using api.Data;
using api.Models;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

// Thrown for OAuth protocol errors; Error is the RFC 6749 error code.
public class OAuthException(string error, string description) : Exception(description)
{
    public string Error { get; } = error;
}

public record OAuthTokenResult(string AccessToken, string RefreshToken, int ExpiresIn);

public record OAuthRegisteredClient(OAuthClient Client, string? ClientSecret);

public class OAuthService(AppDbContext db, IJwtService jwtService, IConfiguration configuration) : IOAuthService
{
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(90);
    private static readonly int AccessTokenSeconds = (int)JwtService.McpAccessTokenLifetime.TotalSeconds;
    // Gemini registers six: its relay's production, test and sandbox hosts, each with two path shapes.
    private const int MaxRedirectUris = 10;
    private const int MaxRedirectUriLength = 2048;
    private const int MaxClientNameLength = 200;
    // Housekeeping for dynamic registration: a client that never got a code is dropped after
    // a day, and one unused for longer than a refresh token lives has no valid tokens left.
    public static readonly TimeSpan UnusedClientLifetime = TimeSpan.FromDays(1);
    public static readonly TimeSpan IdleClientLifetime = RefreshLifetime;

    // Only these hosts (plus loopback, for local tools like MCP Inspector) may receive
    // authorization codes. Anyone can register a client, so without this an attacker
    // could register their own redirect and phish a user into authorizing it.
    // Hosts match exactly: the Gemini entries are Google's OAuth relay, not *.googleusercontent.com.
    private const string DefaultAllowedRedirectHosts =
        "claude.ai,claude.com,chatgpt.com," +
        "oauth-redirect.googleusercontent.com,oauth-redirect-test.googleusercontent.com,oauth-redirect-sandbox.googleusercontent.com";

    private HashSet<string> AllowedRedirectHosts =>
        (configuration["OAuth:AllowedRedirectHosts"] ?? DefaultAllowedRedirectHosts)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public async Task<OAuthRegisteredClient> RegisterClientAsync(
        string? clientName, List<string>? redirectUris, string? tokenEndpointAuthMethod)
    {
        if (redirectUris is null || redirectUris.Count == 0)
            throw new OAuthException("invalid_redirect_uri", "At least one redirect_uri is required.");
        if (redirectUris.Count > MaxRedirectUris)
            throw new OAuthException("invalid_redirect_uri", "Too many redirect_uris.");
        for (var i = 0; i < redirectUris.Count; i++)
        {
            var uri = redirectUris[i];
            if (uri is null || uri.Length > MaxRedirectUriLength)
                throw new OAuthException("invalid_redirect_uri", "redirect_uri is missing or too long.");
            // The URI isn't echoed, only its position: the error ends up in logs and responses.
            if (!IsAllowedRedirectUri(uri))
                throw new OAuthException("invalid_redirect_uri",
                    $"redirect_uris[{i}] not allowed: it must be https on an allowed host, or loopback.");
        }

        var method = tokenEndpointAuthMethod ?? "none";
        if (method is not ("none" or "client_secret_post" or "client_secret_basic"))
            throw new OAuthException("invalid_client_metadata", $"Unsupported token_endpoint_auth_method: {method}");

        await DeleteStaleClientsAsync();

        string? secret = method == "none" ? null : NewToken();
        var name = CleanClientName(clientName);
        var client = new OAuthClient
        {
            Id = Guid.NewGuid(),
            ClientId = NewToken(24),
            ClientSecretHash = secret is null ? null : Hash(secret),
            Name = name.Length == 0 ? "MCP client" : name,
            RedirectUris = redirectUris,
            CreatedAt = DateTime.UtcNow
        };
        db.OAuthClients.Add(client);
        await db.SaveChangesAsync();
        return new OAuthRegisteredClient(client, secret);
    }

    // Deleting a client cascades to its codes and refresh tokens.
    private async Task DeleteStaleClientsAsync()
    {
        var now = DateTime.UtcNow;
        var neverUsedBefore = now - UnusedClientLifetime;
        var idleBefore = now - IdleClientLifetime;
        await db.OAuthClients
            .Where(c => (c.LastUsedAt == null && c.CreatedAt < neverUsedBefore) || c.LastUsedAt < idleBefore)
            .ExecuteDeleteAsync();
    }

    // The name is shown on the login page and written to the logs: drop control and
    // formatting characters (line breaks, bidi overrides) and collapse whitespace.
    public static string CleanClientName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var sb = new StringBuilder(Math.Min(name.Length, MaxClientNameLength));
        foreach (var ch in name)
        {
            var category = char.GetUnicodeCategory(ch);
            if (category is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator)
            {
                if (ch is '\t' or '\n' or '\r' or '\u2028' or '\u2029') sb.Append(' ');
                continue;
            }
            sb.Append(ch);
        }
        var cleaned = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return cleaned.Length <= MaxClientNameLength ? cleaned : cleaned[..MaxClientNameLength].TrimEnd();
    }

    // Validates an authorization request before showing the login page. Errors here are
    // shown to the user instead of redirected, since the redirect itself can't be trusted.
    public async Task<OAuthClient> ValidateAuthorizeRequestAsync(
        string? clientId, string? redirectUri, string? responseType, string? codeChallenge, string? codeChallengeMethod)
    {
        var client = await db.OAuthClients.FirstOrDefaultAsync(c => c.ClientId == clientId)
            ?? throw new OAuthException("invalid_client", "Unknown client.");
        if (redirectUri is null || !client.RedirectUris.Contains(redirectUri))
            throw new OAuthException("invalid_request", "redirect_uri doesn't match the registered ones.");
        if (responseType != "code")
            throw new OAuthException("unsupported_response_type", "Only response_type=code is supported.");
        if (string.IsNullOrEmpty(codeChallenge) || codeChallengeMethod != "S256")
            throw new OAuthException("invalid_request", "PKCE with code_challenge_method=S256 is required.");
        return client;
    }

    // The only protected resource is /mcp, and the tokens are always issued for it, so a
    // client asking for any other resource is refused instead of getting a token it can't use.
    // Omitting it is allowed: older clients don't send it.
    public void ValidateResource(string? resource, string mcpResource)
    {
        if (string.IsNullOrEmpty(resource)) return;
        if (!string.Equals(resource.TrimEnd('/'), mcpResource.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            throw new OAuthException("invalid_target", "The requested resource is not served by this authorization server.");
    }

    public async Task<string> CreateAuthorizationCodeAsync(OAuthClient client, Guid userId, string redirectUri, string codeChallenge)
    {
        // Housekeeping: codes are short-lived, drop the expired ones.
        await db.OAuthAuthorizationCodes.Where(c => c.ExpiresAt < DateTime.UtcNow).ExecuteDeleteAsync();

        var code = NewToken();
        client.LastUsedAt = DateTime.UtcNow;
        db.OAuthAuthorizationCodes.Add(new OAuthAuthorizationCode
        {
            Id = Guid.NewGuid(),
            CodeHash = Hash(code),
            ClientId = client.Id,
            UserId = userId,
            RedirectUri = redirectUri,
            CodeChallenge = codeChallenge,
            ExpiresAt = DateTime.UtcNow.Add(CodeLifetime)
        });
        await db.SaveChangesAsync();
        return code;
    }

    public async Task<OAuthTokenResult> ExchangeCodeAsync(
        string? clientId, string? clientSecret, string? code, string? redirectUri, string? codeVerifier)
    {
        var client = await AuthenticateClientAsync(clientId, clientSecret);
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(codeVerifier))
            throw new OAuthException("invalid_request", "code and code_verifier are required.");

        var codeHash = Hash(code);
        var stored = await db.OAuthAuthorizationCodes
            .Include(c => c.User)
            .FirstOrDefaultAsync(c => c.CodeHash == codeHash);
        if (stored is null)
            throw new OAuthException("invalid_grant", "Invalid authorization code.");

        // Single use: delete before checking anything else so a code can't be retried.
        db.OAuthAuthorizationCodes.Remove(stored);
        await db.SaveChangesAsync();

        if (stored.ExpiresAt < DateTime.UtcNow)
            throw new OAuthException("invalid_grant", "Authorization code expired.");
        if (stored.ClientId != client.Id)
            throw new OAuthException("invalid_grant", "Authorization code was issued to another client.");
        if (stored.RedirectUri != redirectUri)
            throw new OAuthException("invalid_grant", "redirect_uri doesn't match the authorization request.");
        if (!FixedTimeEquals(Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier))), stored.CodeChallenge))
            throw new OAuthException("invalid_grant", "Invalid code_verifier.");

        return await IssueTokensAsync(client, stored.User);
    }

    // Refresh tokens rotate: each use returns a new one and invalidates the old.
    public async Task<OAuthTokenResult> RefreshAsync(string? clientId, string? clientSecret, string? refreshToken)
    {
        var client = await AuthenticateClientAsync(clientId, clientSecret);
        if (string.IsNullOrEmpty(refreshToken))
            throw new OAuthException("invalid_request", "refresh_token is required.");

        var tokenHash = Hash(refreshToken);
        var stored = await db.OAuthRefreshTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash);
        if (stored is null || stored.ClientId != client.Id || stored.ExpiresAt < DateTime.UtcNow)
            throw new OAuthException("invalid_grant", "Invalid or expired refresh token.");

        // Saved together with the new token. If a parallel request already used it, the
        // delete finds no row and EF throws: that request won.
        db.OAuthRefreshTokens.Remove(stored);
        try
        {
            return await IssueTokensAsync(client, stored.User);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new OAuthException("invalid_grant", "Invalid or expired refresh token.");
        }
    }

    private async Task<OAuthTokenResult> IssueTokensAsync(OAuthClient client, User user)
    {
        var accessToken = jwtService.GenerateTokens(user.Id, user.Name, user.Email, client.ClientId).AccessToken;
        var refreshToken = NewToken();
        client.LastUsedAt = DateTime.UtcNow;
        db.OAuthRefreshTokens.Add(new OAuthRefreshToken
        {
            Id = Guid.NewGuid(),
            TokenHash = Hash(refreshToken),
            ClientId = client.Id,
            UserId = user.Id,
            ExpiresAt = DateTime.UtcNow.Add(RefreshLifetime)
        });
        await db.SaveChangesAsync();
        return new OAuthTokenResult(accessToken, refreshToken, AccessTokenSeconds);
    }

    private async Task<OAuthClient> AuthenticateClientAsync(string? clientId, string? clientSecret)
    {
        var client = await db.OAuthClients.FirstOrDefaultAsync(c => c.ClientId == clientId)
            ?? throw new OAuthException("invalid_client", "Unknown client.");
        if (client.ClientSecretHash is not null &&
            (clientSecret is null || !FixedTimeEquals(Hash(clientSecret), client.ClientSecretHash)))
            throw new OAuthException("invalid_client", "Invalid client credentials.");
        return client;
    }

    private bool IsAllowedRedirectUri(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) || !string.IsNullOrEmpty(parsed.Fragment))
            return false;
        if (parsed.IsLoopback)
            return parsed.Scheme is "http" or "https";
        return parsed.Scheme == "https" && AllowedRedirectHosts.Contains(parsed.Host);
    }

    private static string NewToken(int bytes = 32) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
