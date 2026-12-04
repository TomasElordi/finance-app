using System.Security.Claims;
using System.Threading.RateLimiting;
using api.DTOs;
using api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;

namespace api.Infrastructure;

// Limits for the endpoints that create rows or check secrets, in two layers:
//
// 1. In memory (AddApiRateLimiting + [EnableRateLimiting]): per client address and per
//    Lambda instance. Cheap, so it turns away floods before they reach the database, but
//    each instance counts on its own.
// 2. In the database ([DurableRateLimit]): the same count for every instance, so it holds
//    however many of them are running.
//
// Both are off when RateLimiting:Enabled is false (integration tests register many users
// from one address; the tests about limits turn it back on).
public static class RateLimiting
{
    // In-memory policies.
    public const string Registration = "registration";
    public const string Credentials = "credentials";

    // Database limits.
    public const string Signup = "signup";
    public const string Login = "login";
    public const string ClientRegistration = "oauth-register";
    public const string Join = "join";

    public sealed record Limit(int Permits, TimeSpan Window, bool PerUser = false);

    public static readonly IReadOnlyDictionary<string, Limit> Limits = new Dictionary<string, Limit>
    {
        // Accounts created from one address.
        [Signup] = new(10, TimeSpan.FromHours(1)),
        // Password checks from one address, across all emails (web login and the OAuth login
        // page share it). The per-account throttle is in AuthService.
        [Login] = new(30, TimeSpan.FromMinutes(15)),
        // OAuth clients registered from one address.
        [ClientRegistration] = new(20, TimeSpan.FromHours(1)),
        // Invite codes tried by one user.
        [Join] = new(20, TimeSpan.FromHours(1), PerUser: true),
    };

    public const string TooManyMessage = "Demasiados intentos. Probá de nuevo más tarde.";

    public static bool IsEnabled(IConfiguration configuration) =>
        configuration.GetValue("RateLimiting:Enabled", true);

    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<ClientAddress>();
        services.AddScoped<IRequestThrottle, RequestThrottle>();
        var enabled = IsEnabled(configuration);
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
            http.RequestServices.GetRequiredService<ClientAddress>().Resolve(http),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            });
}

// Applies one of RateLimiting.Limits, counted in the database. ThroughWebApp marks the
// endpoints the web frontend calls from its servers: a per-address limit there needs the
// visitor's address (ClientAddress), and stays off until the API can tell visitors apart.
[AttributeUsage(AttributeTargets.Method)]
public sealed class DurableRateLimitAttribute(string name) : Attribute, IAsyncActionFilter
{
    public bool ThroughWebApp { get; init; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var services = http.RequestServices;
        var limit = RateLimiting.Limits[name];
        var address = services.GetRequiredService<ClientAddress>();

        string? subject = limit.PerUser
            ? http.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } user ? "user:" + user : null
            : ThroughWebApp && !address.CanTellWebClientsApart ? null : "ip:" + address.Resolve(http);

        if (subject is not null && RateLimiting.IsEnabled(services.GetRequiredService<IConfiguration>()))
        {
            var count = await services.GetRequiredService<IRequestThrottle>().HitAsync($"{name}:{subject}", limit.Window);
            if (count > limit.Permits)
            {
                http.Response.Headers.RetryAfter = ((int)limit.Window.TotalSeconds).ToString();
                context.Result = new ObjectResult(ApiResponse<object>.Fail(RateLimiting.TooManyMessage))
                {
                    StatusCode = StatusCodes.Status429TooManyRequests
                };
                return;
            }
        }
        await next();
    }
}
