using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;
using Serilog.Sinks.OpenTelemetry;

namespace BuildingBlocks.Observability;

/// <summary>
/// F-64 (B-25, ADR 0012 sections 1-3, D-18): one setup for every .NET service.
/// <list type="bullet">
/// <item>Logs: Serilog, compact JSON (CLEF) to stdout always; OTLP through <c>Serilog.Sinks.OpenTelemetry</c> when
/// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set, configured from the same <c>OTEL_*</c> variables as the SDK.</item>
/// <item>Traces and metrics: the OpenTelemetry SDK with the OTLP exporter, registered only when the endpoint is set
/// (P3): without it nothing is exported and the SDK does not retry <c>localhost:4317</c>.</item>
/// </list>
/// Applications know only the <c>OTEL_*</c> variables; exporters and backends are collector configuration.
/// </summary>
public static class PlatformObservability
{
    /// <summary>The standard variable that switches OTLP export on (ADR 0012 "Export switch").</summary>
    public const string EndpointVariable = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>Log property and span attribute that carry the human-facing correlation id (ADR 0012 section 2).</summary>
    public const string CorrelationProperty = "correlation.id";

    /// <summary>Activity sources exported as traces. Wildcards follow the SDK's <c>AddSource</c> rules.</summary>
    public static readonly IReadOnlyList<string> ActivitySources =
    [
        "BuildingBlocks.Messaging",   // outbox relay and consumer spans (message.handle, ADR 0006)
        "RabbitMQ.Client.*",          // RabbitMQ.Client 7 publisher/subscriber activities
        "Npgsql",                     // database spans: SQL text, never parameter values
        "Hotel.*",
    ];

    /// <summary>Meters exported as metrics: the built-in .NET meters plus the services' own (ADR 0012 section 1).</summary>
    public static readonly IReadOnlyList<string> Meters =
    [
        "Microsoft.AspNetCore.Hosting",
        "Microsoft.AspNetCore.Server.Kestrel",
        "Microsoft.AspNetCore.RateLimiting",
        "Microsoft.AspNetCore.Diagnostics",
        "System.Net.Http",
        "System.Runtime",
        "Npgsql",
        "Booking.*",
        "Pricing.*",
        "Notification.*",
        "Hotel.*",
    ];

    /// <summary>
    /// Request paths whose query string is never recorded (SignalR's <c>access_token</c>, sign-in, and the quote's
    /// <c>guestId</c> from F-71).
    /// </summary>
    private static readonly string[] QueryFreePaths = ["/api/auth", "/hubs", "/api/prices"];

    /// <summary>The OTLP endpoint, or null when export is off.</summary>
    public static Uri? OtlpEndpoint(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var value = configuration[EndpointVariable];
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : null;
    }

    /// <summary>Logs, traces and metrics for <paramref name="serviceName"/> (overridden by <c>OTEL_SERVICE_NAME</c>).</summary>
    public static WebApplicationBuilder AddPlatformObservability(this WebApplicationBuilder builder, string serviceName)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        var configuration = builder.Configuration;
        var endpoint = OtlpEndpoint(configuration);
        var name = configuration["OTEL_SERVICE_NAME"] is { Length: > 0 } configured ? configured : serviceName;

        builder.Services.AddSerilog((services, logger) =>
        {
            logger
                .ReadFrom.Configuration(configuration)
                // Extra sinks registered as ILogEventSink (tests capture events this way). This applies in every
                // environment, so register an ILogEventSink only when it is meant to receive production logs.
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("service.name", name)
                // D-18 redaction, after the other enrichers and before both sinks (T-43).
                .WithPiiRedaction()
                .WriteTo.Console(new CompactJsonFormatter());
            if (endpoint is not null)
            {
                // Second export path for logs (D-18): same endpoint, protocol, headers and resource attributes as the
                // SDK, read from the same configuration (environment variables included).
                logger.WriteTo.OpenTelemetry(
                    options =>
                    {
                        options.Endpoint = endpoint.ToString();
                        options.Protocol = OtlpProtocol.Grpc;
                        options.ResourceAttributes = new Dictionary<string, object> { ["service.name"] = name };
                    },
                    variable => configuration[variable]);
            }
        });

        if (endpoint is null)
        {
            return builder;
        }

        builder.Services.AddOpenTelemetry()
            // Default resource first (SDK, OTEL_RESOURCE_ATTRIBUTES), then the service name; the environment wins.
            .ConfigureResource(resource => resource
                .AddService(name, serviceNamespace: "hotel", autoGenerateServiceInstanceId: true)
                .AddEnvironmentVariableDetector())
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(options =>
                {
                    // Orchestrator probes are not traffic.
                    options.Filter = httpContext => !httpContext.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase);
                    options.EnrichWithHttpRequest = DropSensitiveQuery;
                })
                .AddHttpClientInstrumentation()
                .AddSource([.. ActivitySources])
                .AddOtlpExporter(options => options.Endpoint = endpoint))
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddMeter([.. Meters])
                // Latency histograms point at a sampled trace (ADR 0012 section 1).
                .SetExemplarFilter(ExemplarFilterType.TraceBased)
                .AddOtlpExporter(options => options.Endpoint = endpoint));
        return builder;
    }

    /// <summary>
    /// The gateway (ADR 0012 section 2): an inbound <c>traceparent</c>, <c>tracestate</c> or <c>baggage</c> from the
    /// internet never becomes the parent of the server span, so clients cannot force sampling or forge trace links.
    /// Outbound injection (YARP's HttpClient to the services) is unchanged, so internal hops keep W3C context.
    /// </summary>
    public static IServiceCollection DistrustInboundTraceContext(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        // ASP.NET Core hosting resolves the propagator from DI to extract the parent context of each request.
        services.AddSingleton<DistributedContextPropagator>(new OutboundOnlyPropagator(DistributedContextPropagator.CreateDefaultPropagator()));
        // The SDK's ASP.NET Core instrumentation extracts the request context again with the SDK's default propagator
        // unless that is a plain TraceContextPropagator (and the HttpClient instrumentation injects baggage with it).
        // W3C trace context only: no second extraction, outbound traceparent unchanged, no baggage (process-wide).
        Sdk.SetDefaultTextMapPropagator(new TraceContextPropagator());
        return services;
    }

    /// <summary>
    /// One summary line per request: method, path (never the query string), status and elapsed time.
    /// Health probes log at Verbose so orchestrator polling does not flood the output.
    /// </summary>
    public static IApplicationBuilder UsePlatformRequestLogging(this IApplicationBuilder app) =>
        app.UseSerilogRequestLogging(options =>
        {
            options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0} ms";
            options.GetLevel = (httpContext, _, exception) =>
                exception is not null || httpContext.Response.StatusCode >= 500 ? LogEventLevel.Error
                : httpContext.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase) ? LogEventLevel.Verbose
                : LogEventLevel.Information;
        });

    /// <summary>Removes <c>url.query</c> from server spans of sign-in, SignalR and quote routes (ADR 0012 section 3).</summary>
    internal static void DropSensitiveQuery(Activity activity, HttpRequest request)
    {
        foreach (var path in QueryFreePaths)
        {
            if (request.Path.StartsWithSegments(path, StringComparison.OrdinalIgnoreCase))
            {
                activity.SetTag("url.query", null);
                activity.SetTag("url.full", null);
                return;
            }
        }
    }

    /// <summary>Extracts nothing, injects like the default propagator.</summary>
    private sealed class OutboundOnlyPropagator(DistributedContextPropagator inner) : DistributedContextPropagator
    {
        public override IReadOnlyCollection<string> Fields => inner.Fields;

        public override void Inject(Activity? activity, object? carrier, PropagatorSetterCallback? setter) =>
            inner.Inject(activity, carrier, setter);

        public override void ExtractTraceIdAndState(object? carrier, PropagatorGetterCallback? getter, out string? traceId, out string? traceState)
        {
            traceId = null;
            traceState = null;
        }

        public override IEnumerable<KeyValuePair<string, string?>>? ExtractBaggage(object? carrier, PropagatorGetterCallback? getter) => null;
    }
}
