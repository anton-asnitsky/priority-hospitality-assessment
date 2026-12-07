using Booking.Application.Validation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Booking.Api.Errors;

/// <summary>F-17: ProblemDetails for every error (technical-environment.md section 6, OpenAPI error responses).</summary>
public static class ErrorHandlingSetup
{
    public static IServiceCollection AddApiErrorHandling(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
            ApiProblems.AddStandardExtensions(context.ProblemDetails, context.HttpContext));
        services.AddExceptionHandler<GlobalExceptionHandler>();

        // Model binding and DataAnnotations failures use the same ValidationProblemDetails shape as FluentValidation.
        // PostConfigure: AddControllers' own setup would otherwise replace the factory.
        services.PostConfigure<ApiBehaviorOptions>(options => options.InvalidModelStateResponseFactory = context =>
            new BadRequestObjectResult(WithTrace(ApiProblems.Validation(ToFieldErrors(context.ModelState)), context.HttpContext))
            {
                ContentTypes = { "application/problem+json" },
            });

        return services;
    }

    /// <summary>
    /// Model-state keys as wire field names: <c>$.checkIn</c> (JSON) and <c>CheckIn</c> (DataAnnotations) both become
    /// <c>checkIn</c>; a body that could not be read at all is reported under <c>body</c>.
    /// </summary>
    internal static IEnumerable<FieldError> ToFieldErrors(ModelStateDictionary modelState)
    {
        foreach (var (key, entry) in modelState)
        {
            if (entry.Errors.Count == 0)
            {
                continue;
            }

            var isJson = key.StartsWith('$');
            var path = isJson ? key.TrimStart('$').TrimStart('.') : key;
            var field = path.Length == 0 ? "body" : RequestValidation.ToCamelCase(path);
            foreach (var error in entry.Errors)
            {
                // Input formatter messages are generic (AllowInputFormatterExceptionMessages = false): no type names leak.
                var message = string.IsNullOrEmpty(error.ErrorMessage) ? "The value is not valid." : error.ErrorMessage;
                yield return new FieldError(field, isJson ? "invalid_format" : "invalid_value", message);
            }
        }
    }

    private static ValidationProblemDetails WithTrace(ValidationProblemDetails problem, HttpContext httpContext)
    {
        problem.Extensions["traceId"] = ApiProblems.TraceId(httpContext);
        return problem;
    }
}
