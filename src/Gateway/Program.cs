using Gateway.Edge;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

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

builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("service.name", "gateway")
    .WriteTo.Console(new CompactJsonFormatter()));
builder.Services.AddEdge(builder.Configuration);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseEdgeHygiene();
app.UseAmbiguousPathGuard();
app.UseSerilogRequestLogging(options =>
{
    options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0} ms";
    options.GetLevel = (httpContext, _, exception) =>
        exception is not null || httpContext.Response.StatusCode >= 500 ? LogEventLevel.Error
        : httpContext.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase) ? LogEventLevel.Verbose
        : LogEventLevel.Information;
});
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
