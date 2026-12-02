using System.Security.Claims;
using api.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace api.Tests.Integration.Cards;

// Runs MCP tool classes in-process: services come from a DI scope of the test server and
// the "current user" is a ClaimsPrincipal on a fake HttpContext, as the MCP endpoint sets it.
public sealed class McpToolScope : IDisposable
{
    private readonly IServiceScope _scope;

    public McpToolScope(ApiFactory api, Guid userId)
    {
        _scope = api.Services.CreateScope();
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "Test")),
            RequestServices = _scope.ServiceProvider,
        };
        Accessor = new HttpContextAccessor { HttpContext = context };
    }

    public IHttpContextAccessor Accessor { get; }

    public T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    public void Dispose() => _scope.Dispose();
}
