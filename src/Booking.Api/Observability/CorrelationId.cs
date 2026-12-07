using System.Diagnostics;
using System.Text.RegularExpressions;
using Booking.Application.Abstractions;
using Serilog.Context;

namespace Booking.Api.Observability;

/// <summary>
/// F-42 (B-05, ADR 0012 section 2): <c>X-Correlation-ID</c> is accepted when it matches
/// <c>^[A-Za-z0-9-]{1,64}\z</c>, otherwise a UUIDv7 is generated. The id is echoed on every response, set as span
/// attribute <c>correlation.id</c>, pushed into Serilog's <c>LogContext</c> so every log line of the request carries
/// it, and stored on audit rows through <see cref="ICorrelationContext"/>.
/// </summary>
public static partial class CorrelationId
{
    public const string HeaderName = "X-Correlation-ID";

    /// <summary>Log property and span attribute name.</summary>
    public const string PropertyName = "correlation.id";

    private static readonly object ItemKey = new();

    // \z, not $: $ also matches before a trailing newline.
    [GeneratedRegex(@"^[A-Za-z0-9-]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ValidId();

    /// <summary>The inbound value when it is a valid id, else a new UUIDv7.</summary>
    public static string AcceptOrGenerate(string? inbound) =>
        inbound is not null && ValidId().IsMatch(inbound) ? inbound : Guid.CreateVersion7().ToString();

    /// <summary>The id of this request, once the middleware has run.</summary>
    public static string? Of(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        return httpContext.Items.TryGetValue(ItemKey, out var value) ? value as string : null;
    }

    public static IServiceCollection AddCorrelationId(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICorrelationContext, HttpCorrelationContext>();
        return services;
    }

    /// <summary>First in the pipeline, so error responses and the request log line carry the id too.</summary>
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app) =>
        app.Use(async (httpContext, next) =>
        {
            // Only the first header value counts; a list (comma) fails the pattern and is replaced.
            var id = AcceptOrGenerate(httpContext.Request.Headers[HeaderName].Count == 1 ? httpContext.Request.Headers[HeaderName][0] : null);
            httpContext.Items[ItemKey] = id;
            httpContext.Response.OnStarting(() =>
            {
                httpContext.Response.Headers[HeaderName] = id;
                return Task.CompletedTask;
            });
            Activity.Current?.SetTag(PropertyName, id);
            using (LogContext.PushProperty(PropertyName, id))
            {
                await next(httpContext);
            }
        });

    private sealed class HttpCorrelationContext(IHttpContextAccessor accessor) : ICorrelationContext
    {
        public string? CorrelationId => accessor.HttpContext is { } httpContext ? Of(httpContext) : null;
    }
}
