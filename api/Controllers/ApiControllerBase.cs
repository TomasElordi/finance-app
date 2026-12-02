using api.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace api.Controllers;

// Base for the JSON API controllers. Errors are handled by ApiExceptionFilter: actions
// just call the service and return the result.
[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    protected Guid UserId => User.GetUserId();
}
