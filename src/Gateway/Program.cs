using BuildingBlocks.Observability;
using Gateway.Edge;

// F-50 (B-02, ADR 0010): the single public entry point in full mode. Routes /api/** to booking-api and everything
// else to the SPA; internal paths are never routed. Edge policy lives here once: trusted client address, token
// pre-check (authentication only), ADR 0016 rate limits and headers, correlation id, CORS for dev origins.
var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    // Same body cap as the SPA's nginx; headers must arrive quickly (slowloris, T-09).
    kestrel.Limits.MaxRequestBodySize = 64 * 1024;
    kestrel.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
});

builder.AddPlatformObservability("gateway");
// The browser's traceparent is not trusted (ADR 0012 section 2): the gateway starts a new root trace.
builder.Services.DistrustInboundTraceContext();
builder.Services.AddEdge(builder.Configuration);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseEdgeHygiene();
app.UseAmbiguousPathGuard();
app.UsePlatformRequestLogging();
app.UseRouting();
app.UseCors();
app.UseAuthentication();
// Before authorization: requests the fallback policy rejects with 401 still count against the limits
// (ADR 0016 "global"), and authentication has already run, so per-user partitions see the user.
app.UseRateLimiter();
app.UseAuthorization();

// The gateway's own liveness; it does not include the upstreams (deployment.md section 2.4).
app.MapGet("/health/live", () => Results.Text("Healthy")).AllowAnonymous().DisableRateLimiting();

// Never routed (ADR 0010): internal APIs, the key document, upstream health detail, metrics and Swagger.
foreach (var prefix in new[] { "/internal", "/.well-known", "/health", "/metrics", "/swagger" })
{
    app.Map($"{prefix}/{{**rest}}", NotFound).AllowAnonymous();
    app.Map(prefix, NotFound).AllowAnonymous();
}

app.MapReverseProxy(proxy =>
{
    proxy.UseHopGuard();
    // The default proxy pipeline, which a custom one must repeat.
    proxy.UseSessionAffinity();
    proxy.UseLoadBalancing();
    proxy.UsePassiveHealthChecks();
});

await app.RunAsync();

static Task NotFound(HttpContext httpContext) =>
    Problems.WriteAsync(httpContext, StatusCodes.Status404NotFound, "not_found", "Not Found");

/// <summary>Entry point; public so <c>WebApplicationFactory&lt;Program&gt;</c> can host the gateway in tests.</summary>
public partial class Program;
