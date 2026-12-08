using System.Diagnostics;

namespace Loyalty.Api.Endpoints;

/// <summary>
/// <c>X-Correlation-ID</c> (F-42), as in booking-api: echoed when valid (1..64 of <c>[A-Za-z0-9-]</c>), otherwise the
/// trace id; pushed to the Serilog log context as <c>correlation.id</c>.
/// </summary>
internal sealed partial class CorrelationMiddleware(RequestDelegate next)
{
    public const string Header = "X-Correlation-ID";

    // \z, not $: $ also matches before a trailing newline.
    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z0-9-]{1,64}\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex ValidId();

    public async Task InvokeAsync(HttpContext context)
    {
        // Only a single header value counts; a list is replaced.
        var incoming = context.Request.Headers[Header];
        var id = incoming.Count == 1 && incoming[0] is { } value && ValidId().IsMatch(value)
            ? value
            : Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
        context.Response.Headers[Header] = id;
        // Events this request causes (a tier change after an adjustment) carry the same correlation id.
        context.RequestServices.GetRequiredService<Infrastructure.Persistence.CorrelationScope>().Id = id;
        using (Serilog.Context.LogContext.PushProperty("correlation.id", id))
        {
            await next(context);
        }
    }
}
