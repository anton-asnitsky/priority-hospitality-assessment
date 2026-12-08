using System.Diagnostics;
using Booking.Application.Validation;
using Booking.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Booking.Api.Errors;

/// <summary>
/// The one place where errors become RFC 9457 ProblemDetails (ADR 0003, OpenAPI <c>ProblemDetails</c>):
/// every response carries <c>type</c>, <c>title</c>, <c>status</c>, a stable <c>code</c> and the <c>traceId</c>.
/// </summary>
public static class ApiProblems
{
    public const string ProblemTypeBase = "https://hotel-booking.example/problems/";
    public const string ValidationType = "https://tools.ietf.org/html/rfc9110#section-15.5.1";
    public const string ServerErrorType = "https://tools.ietf.org/html/rfc9110#section-15.6.1";
    public const string InternalErrorCode = "internal_error";
    public const string ServerErrorTitle = "An unexpected error occurred.";

    /// <summary>Default <c>code</c> for responses that have none of their own (404 route, 405, 415, ...).</summary>
    private static readonly Dictionary<int, string> CodesByStatus = new()
    {
        [StatusCodes.Status400BadRequest] = "bad_request",
        [StatusCodes.Status401Unauthorized] = "unauthorized",
        [StatusCodes.Status403Forbidden] = "forbidden",
        [StatusCodes.Status404NotFound] = "not_found",
        [StatusCodes.Status405MethodNotAllowed] = "method_not_allowed",
        [StatusCodes.Status406NotAcceptable] = "not_acceptable",
        [StatusCodes.Status409Conflict] = "conflict",
        [StatusCodes.Status413PayloadTooLarge] = "payload_too_large",
        [StatusCodes.Status415UnsupportedMediaType] = "unsupported_media_type",
        [StatusCodes.Status422UnprocessableEntity] = "unprocessable",
        [StatusCodes.Status429TooManyRequests] = "rate_limited",
        [StatusCodes.Status500InternalServerError] = InternalErrorCode,
    };

    public static int StatusOf(DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.Unprocessable => StatusCodes.Status422UnprocessableEntity,
            ErrorType.Gone => StatusCodes.Status410Gone,
            _ => StatusCodes.Status500InternalServerError,
        };
    }

    /// <summary>ProblemDetails for a domain error; <see cref="ValidationError"/> becomes <c>ValidationProblemDetails</c>.</summary>
    public static ProblemDetails From(DomainError error, HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(httpContext);

        ProblemDetails problem = error switch
        {
            ValidationError validation => Validation(validation.Errors),
            { Type: ErrorType.Failure } => new ProblemDetails { Type = ServerErrorType, Title = ServerErrorTitle },
            _ => new ProblemDetails { Type = ProblemTypeBase + error.Code.Replace('_', '-'), Title = error.Description },
        };
        problem.Status = StatusOf(error);
        problem.Extensions["code"] = error.Type == ErrorType.Failure ? InternalErrorCode : error.Code;
        problem.Extensions["traceId"] = TraceId(httpContext);
        return problem;
    }

    /// <summary><c>ValidationProblemDetails</c> keyed by field: <c>errors</c> (messages) and <c>errorCodes</c> (stable codes).</summary>
    public static ValidationProblemDetails Validation(IEnumerable<FieldError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var byField = errors.GroupBy(e => e.Field, StringComparer.Ordinal).ToList();
        var problem = new ValidationProblemDetails(byField.ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray(), StringComparer.Ordinal))
        {
            Type = ValidationType,
            Title = "One or more validation errors occurred.",
            Status = StatusCodes.Status400BadRequest,
        };
        problem.Extensions["code"] = ValidationError.ValidationFailedCode;
        problem.Extensions["errorCodes"] = byField.ToDictionary(g => g.Key, g => g.Select(e => e.Code).Distinct(StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);
        return problem;
    }

    /// <summary>
    /// Adds the <c>code</c> and <c>traceId</c> that every problem response carries, unless already set. Runs inside
    /// <c>ProblemDetailsFactory</c> too, so controllers return <c>this.Problem(DomainError)</c>, not
    /// <c>ControllerBase.Problem(extensions: { code })</c> (that would add <c>code</c> twice).
    /// </summary>
    public static void AddStandardExtensions(ProblemDetails problem, HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(problem);
        ArgumentNullException.ThrowIfNull(httpContext);
        if (problem.Status is { } status && CodesByStatus.TryGetValue(status, out var code))
        {
            problem.Extensions.TryAdd("code", code);
        }

        problem.Extensions.TryAdd("traceId", TraceId(httpContext));
    }

    public static string TraceId(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        return Activity.Current?.Id ?? httpContext.TraceIdentifier;
    }
}

/// <summary>Controller helpers: <c>return this.Problem(result.Error);</c>.</summary>
public static class ControllerProblemExtensions
{
    public static ObjectResult Problem(this ControllerBase controller, DomainError error)
    {
        ArgumentNullException.ThrowIfNull(controller);
        var problem = ApiProblems.From(error, controller.HttpContext);
        return new ObjectResult(problem)
        {
            StatusCode = problem.Status,
            ContentTypes = { "application/problem+json" },
        };
    }
}
