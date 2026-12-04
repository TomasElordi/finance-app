using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace api.Infrastructure;

// Rejects a request whose body is larger than the limit before it is read or bound.
// Behind API Gateway the Lambda gets the whole body with its Content-Length, so that is
// what is checked; [RequestSizeLimit] only acts on servers that stream the body (Kestrel).
// For a streamed body without Content-Length the server's own limit is lowered as well.
// The response uses the OAuth error shape (RFC 7591), since only /oauth endpoints use it.
[AttributeUsage(AttributeTargets.Method)]
public sealed class MaxRequestBodySizeAttribute(long bytes) : Attribute, IResourceFilter
{
    public long Bytes { get; } = bytes;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var http = context.HttpContext;
        if (http.Request.ContentLength > Bytes)
        {
            context.Result = new ObjectResult(new { error = "invalid_request", error_description = "Request body too large." })
            {
                StatusCode = StatusCodes.Status413PayloadTooLarge
            };
            return;
        }
        var feature = http.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false })
            feature.MaxRequestBodySize = Bytes;
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }
}
