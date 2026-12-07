using System.Diagnostics;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;

namespace Gateway.Edge;

/// <summary>Gateway-made errors look like booking-api's (RFC 9457 + <c>code</c> + <c>traceId</c>, OpenAPI <c>ProblemDetails</c>).</summary>
internal static class Problems
{
    public static Task WriteAsync(HttpContext httpContext, int status, string code, string title, TimeSpan? retryAfter = null)
    {
        httpContext.Response.StatusCode = status;
        if (retryAfter is { } wait)
        {
            httpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        var problem = new ProblemDetails
        {
            Type = status switch
            {
                StatusCodes.Status401Unauthorized => "https://tools.ietf.org/html/rfc9110#section-15.5.2",
                StatusCodes.Status404NotFound => "https://tools.ietf.org/html/rfc9110#section-15.5.5",
                StatusCodes.Status429TooManyRequests => "https://tools.ietf.org/html/rfc6585#section-4",
                _ => "https://tools.ietf.org/html/rfc9110",
            },
            Title = title,
            Status = status,
            Extensions =
            {
                ["code"] = code,
                ["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier,
            },
        };
        return httpContext.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json", httpContext.RequestAborted);
    }
}
