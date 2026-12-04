using api.Infrastructure;
using Microsoft.AspNetCore.RateLimiting;
using api.DTOs;
using api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace api.Controllers;

[Route("api/auth")]
public class AuthController(ILogger<AuthController> logger, IAuthService authService, ITokenRevocationService revocation, ClientAddress clientAddress) : ApiControllerBase
{
    [HttpPost("register")]
    [EnableRateLimiting(RateLimiting.Registration)]
    [DurableRateLimit(RateLimiting.Signup, ThroughWebApp = true)]
    [ProducesResponseType(typeof(ApiResponse<AuthResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Register([FromBody] RegisterRequestDto dto)
    {
        logger.LogInformation("Register for {Email}", MaskEmail(dto.Email));
        var address = clientAddress.CanTellWebClientsApart ? clientAddress.Resolve(HttpContext) : null;
        var result = await authService.RegisterAsync(dto, address);
        logger.LogInformation("User {User} created", result.User.Id);
        return Ok(ApiResponse<AuthResponseDto>.Ok(result));
    }

    // Wrong credentials and lockouts reach the client through ApiExceptionFilter (400 / 429),
    // with the same message whether the email exists or not.
    [HttpPost("login")]
    [EnableRateLimiting(RateLimiting.Credentials)]
    [DurableRateLimit(RateLimiting.Login, ThroughWebApp = true)]
    [ProducesResponseType(typeof(ApiResponse<AuthResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Login([FromBody] LoginRequestDto dto)
    {
        logger.LogInformation("Login for {Email}", MaskEmail(dto.Email));
        return Ok(ApiResponse<AuthResponseDto>.Ok(await authService.LoginAsync(dto, clientAddress.Resolve(HttpContext))));
    }

    [HttpPost("refresh")]
    [EnableRateLimiting(RateLimiting.Credentials)]
    [ProducesResponseType(typeof(ApiResponse<AuthResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Refresh([FromBody] RefreshRequestDto dto) =>
        Ok(ApiResponse<AuthResponseDto>.Ok(await authService.RefreshAsync(dto.RefreshToken)));

    // Revokes the access token used for this request and this session's refresh token.
    // Other sessions and MCP connections are left alone; they have their own endpoints below.
    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout([FromBody] LogoutRequestDto? dto)
    {
        if (HttpContext.Items[AccessTokenInfo.HttpContextKey] is AccessTokenInfo token)
            await revocation.RevokeAsync(token);
        await authService.LogoutAsync(UserId, dto?.RefreshToken);
        return NoContent();
    }

    // Closes every web session of the user, this one included. MCP clients stay connected.
    // Answers with an ApiResponse (not 204) so the frontend can tell success from an empty 401.
    [HttpPost("sessions/revoke")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RevokeSessions()
    {
        await revocation.RevokeWebSessionsAsync(UserId);
        logger.LogInformation("Web sessions revoked for User: {User}", UserId);
        return Ok(ApiResponse<object>.Ok(new { }));
    }

    // Wrong current password (400) and lockout (429) reach the client through ApiExceptionFilter.
    // On success every session (web and MCP) is closed, this one included.
    [HttpPost("password")]
    [Authorize]
    [EnableRateLimiting(RateLimiting.Credentials)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequestDto dto)
    {
        await authService.ChangePasswordAsync(UserId, dto, clientAddress.Resolve(HttpContext));
        logger.LogInformation("Password changed for User: {User}", UserId);
        return Ok(ApiResponse<object>.Ok(new { }));
    }

    // Disconnects every MCP (OAuth) client of the user: their refresh tokens are deleted
    // and the access tokens they already hold stop working.
    [HttpPost("mcp/revoke")]
    [Authorize]
    [ProducesResponseType(typeof(ApiResponse<RevokeMcpResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RevokeMcpClients()
    {
        var clients = await revocation.RevokeMcpClientsAsync(UserId);
        logger.LogInformation("MCP clients revoked for User: {User} ({Clients} connected)", UserId, clients);
        return Ok(ApiResponse<RevokeMcpResponseDto>.Ok(new RevokeMcpResponseDto { Clients = clients }));
    }

    // Logs keep enough to tell accounts apart ("t***@example.com") without storing addresses.
    private static string MaskEmail(string? email)
    {
        var value = email?.Trim() ?? "";
        var at = value.IndexOf('@');
        return at <= 0 ? "***" : $"{value[0]}***{value[at..]}";
    }
}
