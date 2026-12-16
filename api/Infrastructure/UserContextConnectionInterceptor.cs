using System.Data.Common;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace api.Infrastructure;

// Tells Postgres who the request's user is, for the row level security policies
// (migration AddRowLevelSecurityPolicies): every connection EF opens gets app.user_id set to
// the authenticated user, or emptied when there is none, so those policies show nothing.
// Same for REST and MCP: both run inside the request's HttpContext.
//
// Per connection and not per transaction because EF runs most queries without one. The
// setting is for the session; it's set on every open, so a pooled connection never carries
// another request's user.
public sealed class UserContextConnectionInterceptor(IHttpContextAccessor httpContextAccessor) : DbConnectionInterceptor
{
    private const string Sql = "SELECT set_config('app.user_id', @user_id, false)";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = CreateCommand(connection);
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var command = CreateCommand(connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private DbCommand CreateCommand(DbConnection connection)
    {
        var command = connection.CreateCommand();
        command.CommandText = Sql;
        command.Parameters.Add(new NpgsqlParameter("user_id", CurrentUserId()?.ToString() ?? ""));
        return command;
    }

    // Only an authenticated user: during authentication itself (token revocation check)
    // there is none yet, and those queries only touch tables open to the app.
    private Guid? CurrentUserId()
    {
        var user = httpContextAccessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return null;
        return Guid.TryParse(user.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;
    }
}
