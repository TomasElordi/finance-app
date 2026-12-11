using api.Controllers;

namespace api.Tests.Unit;

// What the OAuth logs record about a redirect_uri: enough to tell clients and Gemini's relay
// variants apart, without the per-user id in Gemini's paths.
public class OAuthRedirectSummaryTests
{
    [Theory]
    [InlineData("https://oauth-redirect.googleusercontent.com/r/user_bound_custom-mcp-123-finance", "oauth-redirect.googleusercontent.com/r")]
    [InlineData("https://oauth-redirect-test.googleusercontent.com/a/user_bound_custom-mcp-123-finance", "oauth-redirect-test.googleusercontent.com/a")]
    [InlineData("https://claude.ai/api/mcp/auth_callback", "claude.ai/api")]
    [InlineData("https://chatgpt.com/connector_platform_oauth_redirect?x=secret", "chatgpt.com/connector_platform_oauth_redirect")]
    [InlineData("http://localhost:6274/", "localhost")]
    [InlineData("not a uri", "(invalid)")]
    [InlineData(null, "(invalid)")]
    public void RedirectSummary_KeepsHostAndFirstSegmentOnly(string? uri, string expected)
    {
        Assert.Equal(expected, OAuthController.RedirectSummary(uri));
    }
}
