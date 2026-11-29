using ABRESAN.Domain.Common;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;

namespace ABRESAN.Api.Common;

public static class ResultHttpExtensions
{
    public static IActionResult ToProblemResult(this ControllerBase controller, Error error)
    {
        var statusCode = error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.TooManyRequests => StatusCodes.Status429TooManyRequests,
            ErrorType.Unavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError
        };

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = error.Code,
            Detail = error.Message,
            Instance = controller.HttpContext.Request.Path.Value
        };

        problem.Extensions["requestId"] = controller.HttpContext.TraceIdentifier;
        return new ObjectResult(problem) { StatusCode = statusCode };
    }

    public static IActionResult ToValidationProblemResult(this ControllerBase controller, ValidationResult validationResult)
    {
        var errors = validationResult.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(
                g => g.Key,
                g => g.Select(e => e.ErrorMessage).Distinct().ToArray());

        var problem = new ValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "validation.failed",
            Detail = "اطلاعات ارسال‌شده نامعتبر است.",
            Instance = controller.HttpContext.Request.Path.Value
        };

        problem.Extensions["requestId"] = controller.HttpContext.TraceIdentifier;
        return new BadRequestObjectResult(problem);
    }
}
