using api.DTOs;
using api.Exceptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace api.Infrastructure;

// Turns the domain exceptions thrown by services into HTTP responses, in one place, so
// controllers stay free of try/catch. Every error keeps the ApiResponse shape the
// frontend reads ({ success: false, message }). Anything unexpected is a 500 with a
// generic message: details only go to the log.
public sealed class ApiExceptionFilter(ILogger<ApiExceptionFilter> logger) : IExceptionFilter
{
    public const string InternalErrorMessage = "Internal Server Error";

    public void OnException(ExceptionContext context)
    {
        var (status, message) = context.Exception switch
        {
            ValidationException ex => (StatusCodes.Status400BadRequest, ex.Message),
            // Kept as 400 (not 409) because the frontend already handles it that way.
            DuplicateEmailException ex => (StatusCodes.Status400BadRequest, ex.Message),
            NotFoundException ex => (StatusCodes.Status404NotFound, ex.Message),
            ForbiddenException ex => (StatusCodes.Status403Forbidden, ex.Message),
            ConflictException ex => (StatusCodes.Status409Conflict, ex.Message),
            TooManyAttemptsException ex => (StatusCodes.Status429TooManyRequests, ex.Message),
            _ => (StatusCodes.Status500InternalServerError, InternalErrorMessage),
        };

        var action = context.ActionDescriptor.DisplayName;
        if (status == StatusCodes.Status500InternalServerError)
            logger.LogError(context.Exception, "Unhandled error on {Action}", action);
        else
            logger.LogInformation("{Status} on {Action}: {Message}", status, action, message);

        context.Result = new ObjectResult(ApiResponse<object>.Fail(message)) { StatusCode = status };
        context.ExceptionHandled = true;
    }
}
