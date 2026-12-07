using Booking.Application.Abstractions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Booking.Api.Errors;

/// <summary>
/// Last line of error handling: known database outcomes (overlap -> 409 <c>room_unavailable</c>, concurrent
/// change -> 409 <c>concurrency_conflict</c>) become their ProblemDetails; anything else is logged with its
/// stack trace and answered with a bare 500 <c>internal_error</c>, never with exception details.
/// </summary>
internal sealed partial class GlobalExceptionHandler(
    IPersistenceErrorTranslator translator,
    IProblemDetailsService problemDetails,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    /// <summary>Non-standard "client closed request" status (nginx): logged, never sent to a client that has gone.</summary>
    private const int ClientClosedRequest = 499;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ProblemDetails problem;
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            LogClientAborted(logger, httpContext.Request.Method, httpContext.Request.Path);
            httpContext.Response.StatusCode = ClientClosedRequest;
            return true;
        }

        if (translator.Translate(exception) is { } error)
        {
            // Code and exception type only: driver messages can carry row values (PII).
            LogTranslated(logger, error.Code, exception.GetType().Name);
            problem = ApiProblems.From(error, httpContext);
        }
        else if (exception is BadHttpRequestException badRequest)
        {
            LogBadRequest(logger, badRequest.StatusCode, httpContext.Request.Method, httpContext.Request.Path);
            problem = new ProblemDetails { Status = badRequest.StatusCode };
        }
        else
        {
            LogUnhandled(logger, httpContext.Request.Method, httpContext.Request.Path, exception);
            problem = new ProblemDetails
            {
                Type = ApiProblems.ServerErrorType,
                Title = ApiProblems.ServerErrorTitle,
                Status = StatusCodes.Status500InternalServerError,
            };
        }

        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        // No Exception on the context: the response must not depend on (or leak) exception details.
        if (!await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem }))
        {
            // No writer accepts the request's Accept header (e.g. text/html): still answer with the contract's problem+json.
            ApiProblems.AddStandardExtensions(problem, httpContext);
            await httpContext.Response.WriteAsJsonAsync(problem, (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json", cancellationToken);
        }

        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception for {Method} {Path}")]
    private static partial void LogUnhandled(ILogger logger, string method, PathString path, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Database outcome {ExceptionType} mapped to {Code}")]
    private static partial void LogTranslated(ILogger logger, string code, string exceptionType);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Bad request {Status} for {Method} {Path}")]
    private static partial void LogBadRequest(ILogger logger, int status, string method, PathString path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Client closed the request {Method} {Path}")]
    private static partial void LogClientAborted(ILogger logger, string method, PathString path);
}
