using System.Threading.RateLimiting;
using api.DTOs;
using Microsoft.AspNetCore.RateLimiting;

namespace api.Infrastructure;

// Per-IP limits for the anonymous endpoints that create rows or check passwords
// (account and OAuth client registration, login, token), plus joining a shared group,
// so invite codes can't be guessed by brute force. The counters live in memory, so on
// Lambda each instance counts on its own: a speed bump against scripted abuse, on top of
// API Gateway's global throttling and the per-account login lockout, not a hard quota.
public static class RateLimiting
{
    public const string Registration = "registration";
    public const string Credentials = "credentials";

    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        // Integration tests register many users from one address.
        var enabled = configuration.GetValue("RateLimiting:Enabled", true);
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, token) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                await context.HttpContext.Response.WriteAsJsonAsync(
                    ApiResponse<object>.Fail("Demasiados intentos. Probá de nuevo en un minuto."), token);
            };
            options.AddPolicy(Registration, http => Partition(http, enabled ? 10 : int.MaxValue));
            options.AddPolicy(Credentials, http => Partition(http, enabled ? 30 : int.MaxValue));
        });
        return services;
    }

    private static RateLimitPartition<string> Partition(HttpContext http, int permitsPerMinute) =>
        RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            });
}
