using api.DTOs;
using api.Exceptions;
using api.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;

namespace api.Tests.Unit;

public class ApiExceptionFilterTests
{
    private static ExceptionContext Run(Exception exception)
    {
        var action = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());
        var context = new ExceptionContext(action, []) { Exception = exception };
        new ApiExceptionFilter(NullLogger<ApiExceptionFilter>.Instance).OnException(context);
        return context;
    }

    public static TheoryData<Exception, int> DomainErrors => new()
    {
        { new ValidationException("bad"), 400 },
        { new DuplicateEmailException("dup"), 400 },
        { new NotFoundException("missing"), 404 },
        { new ForbiddenException("no"), 403 },
        { new ConflictException("conflict"), 409 },
        { new TooManyAttemptsException("slow down"), 429 },
    };

    [Theory]
    [MemberData(nameof(DomainErrors))]
    public void DomainException_MapsToStatusAndKeepsMessage(Exception exception, int status)
    {
        var context = Run(exception);

        var result = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(status, result.StatusCode);
        var body = Assert.IsType<ApiResponse<object>>(result.Value);
        Assert.False(body.Success);
        Assert.Equal(exception.Message, body.Message);
        Assert.True(context.ExceptionHandled);
    }

    [Fact]
    public void UnexpectedException_Is500WithoutDetails()
    {
        var context = Run(new InvalidOperationException("connection string Password=secret"));

        var result = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(500, result.StatusCode);
        var body = Assert.IsType<ApiResponse<object>>(result.Value);
        Assert.Equal(ApiExceptionFilter.InternalErrorMessage, body.Message);
    }
}
