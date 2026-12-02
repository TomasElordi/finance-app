using api.Exceptions;

namespace api.Mcp;

public static class McpErrors
{
    // Domain errors come back as text so the model can explain them or retry.
    public static async Task<object> Run(Func<Task<object>> action)
    {
        try
        {
            return await action();
        }
        catch (ValidationException ex)
        {
            return $"Validation error: {ex.Message}";
        }
        catch (NotFoundException ex)
        {
            return $"Not found: {ex.Message}";
        }
        catch (ForbiddenException ex)
        {
            return $"Forbidden: {ex.Message}";
        }
        catch (ConflictException ex)
        {
            return $"Conflict: {ex.Message}";
        }
    }

    public static void ValidatePeriod(int year, int month) => api.Services.Period.Validate(year, month);
}
