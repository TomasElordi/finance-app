using System.Security.Claims;

namespace api.Infrastructure;

public static class ClaimsPrincipalExtensions
{
    // The authenticated user's id. Only valid behind [Authorize] / RequireAuthorization:
    // the JWT pipeline (Program.cs) already rejects tokens without a valid user id.
    public static Guid GetUserId(this ClaimsPrincipal? user) =>
        Guid.TryParse(user?.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id)
            ? id
            : throw new UnauthorizedAccessException("No authenticated user.");
}
