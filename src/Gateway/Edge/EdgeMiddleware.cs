using System.Diagnostics;
using System.Text.RegularExpressions;
using Serilog.Context;

namespace Gateway.Edge;

/// <summary>Request and response hygiene at the edge (ADR 0010 "Correlation ID" and "Headers", ADR 0016 section 2).</summary>
internal static partial class EdgeMiddleware
{
    public const string CorrelationHeader = "X-Correlation-ID";

    /// <summary>
    /// Client-sent identity and tracing headers are dropped before proxying: services derive identity only from the
    /// validated JWT (ADR 0014, T-07), and an inbound <c>traceparent</c> from the internet is not trusted (ADR 0012).
    /// </summary>
    private static readonly string[] StrippedRequestHeaders =
        ["X-Role", "traceparent", "tracestate", "baggage", "Forwarded", "X-Forwarded-Host", "X-Forwarded-Proto", "X-Forwarded-Prefix", "X-Real-IP"];

    /// <summary>Set only when the upstream did not: nginx's own headers (CSP with the style nonce, D-14) win.</summary>
    private static readonly (string Name, string Value)[] SecurityHeaders =
    [
        ("X-Content-Type-Options", "nosniff"),
        ("X-Frame-Options", "DENY"),
        ("Referrer-Policy", "no-referrer"),
        ("Permissions-Policy", "camera=(), microphone=(), geolocation=(), payment=()"),
        ("Cross-Origin-Opener-Policy", "same-origin"),
        ("Cross-Origin-Resource-Policy", "same-origin"),
        // API answers and gateway errors are JSON: nothing in them may load or frame anything.
        ("Content-Security-Policy", "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'"),
    ];

    [GeneratedRegex(@"^[A-Za-z0-9-]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ValidCorrelationId();

    public static IApplicationBuilder UseEdgeHygiene(this IApplicationBuilder app) =>
        app.Use(async (httpContext, next) =>
        {
            var request = httpContext.Request;
            var inbound = request.Headers[CorrelationHeader];
            var id = inbound.Count == 1 && inbound[0] is { } value && ValidCorrelationId().IsMatch(value) ? value : Guid.CreateVersion7().ToString();
            // Upstreams receive and log the same id (ADR 0010); YARP copies request headers.
            request.Headers[CorrelationHeader] = id;
            foreach (var name in request.Headers.Keys.Where(IsStripped).ToList())
            {
                request.Headers.Remove(name);
            }

            httpContext.Response.OnStarting(() =>
            {
                var headers = httpContext.Response.Headers;
                headers[CorrelationHeader] = id;
                headers.Remove("Server");
                headers.Remove("X-Powered-By");
                foreach (var (name, headerValue) in SecurityHeaders)
                {
                    if (!headers.ContainsKey(name))
                    {
                        headers[name] = headerValue;
                    }
                }

                // API answers carry tokens and personal data (T-28).
                if (request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) && !headers.ContainsKey("Cache-Control"))
                {
                    headers.CacheControl = "no-store";
                }

                return Task.CompletedTask;
            });

            Activity.Current?.SetTag("correlation.id", id);
            using (LogContext.PushProperty("correlation.id", id))
            {
                await next(httpContext);
            }
        });

    private static bool IsStripped(string name) =>
        name.StartsWith("X-User-", StringComparison.OrdinalIgnoreCase)
        || StrippedRequestHeaders.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Set by the SPA's nginx on everything it proxies to the gateway. A request that carries it and would go back to
    /// the frontend is a proxy loop (security review F-50, H1), so it stops here; the header never reaches an upstream.
    /// </summary>
    public const string HopHeader = "X-Edge-Hop";

    /// <summary>
    /// Encoded separators and empty segments make the gateway and nginx disagree about the path (<c>/api%2Faudit-log</c>
    /// misses the <c>/api</c> route here but matches <c>location /api/</c> there): rejected before routing.
    /// </summary>
    public static IApplicationBuilder UseAmbiguousPathGuard(this IApplicationBuilder app) =>
        app.Use(async (httpContext, next) =>
        {
            var raw = httpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()?.RawTarget ?? string.Empty;
            var query = raw.IndexOf('?', StringComparison.Ordinal);
            var rawPath = query < 0 ? raw : raw[..query];
            if (IsAmbiguous(rawPath) || IsAmbiguous(httpContext.Request.Path.Value ?? string.Empty))
            {
                await Problems.WriteAsync(httpContext, StatusCodes.Status400BadRequest, "invalid_path", "Bad Request");
                return;
            }

            await next(httpContext);
        });

    /// <summary>Runs inside the proxy pipeline, where the chosen cluster is known.</summary>
    public static void UseHopGuard(this IReverseProxyApplicationBuilder proxy) =>
        proxy.Use(async (httpContext, next) =>
        {
            var looped = httpContext.Request.Headers.ContainsKey(HopHeader)
                && httpContext.GetReverseProxyFeature().Route.Config.ClusterId == "frontend";
            httpContext.Request.Headers.Remove(HopHeader);
            if (looped)
            {
                await Problems.WriteAsync(httpContext, StatusCodes.Status508LoopDetected, "loop_detected", "Loop Detected");
                return;
            }

            await next();
        });

    internal static bool IsAmbiguous(string path) =>
        path.Contains("%2F", StringComparison.OrdinalIgnoreCase)
        || path.Contains("%5C", StringComparison.OrdinalIgnoreCase)
        || path.Contains('\\', StringComparison.Ordinal)
        || path.Contains("//", StringComparison.Ordinal);
}
