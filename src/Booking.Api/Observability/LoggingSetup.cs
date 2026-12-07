using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Booking.Api.Observability;

/// <summary>
/// F-42 (B-05, ADR 0012 / D-18): Serilog writes compact JSON (CLEF) to stdout, one object per line. Application code
/// keeps logging through <c>ILogger&lt;T&gt;</c> and <c>[LoggerMessage]</c>. Every event carries <c>correlation.id</c>
/// from the <c>LogContext</c> and the service name. Levels come from the <c>Serilog</c> configuration section.
/// The OTLP sink joins with the collector (F-64).
/// </summary>
public static class LoggingSetup
{
    public const string ServiceName = "booking-api";

    public static WebApplicationBuilder AddJsonLogging(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddSerilog((services, logger) => logger
            .ReadFrom.Configuration(builder.Configuration)
            // Extra sinks registered as ILogEventSink (tests capture events this way). This applies in every
            // environment, so register an ILogEventSink only when it is meant to receive production logs.
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("service.name", ServiceName)
            .WriteTo.Console(new CompactJsonFormatter()));
        return builder;
    }

    /// <summary>
    /// One summary line per request: method, path (never the query string), status and elapsed time.
    /// Health probes log at Verbose so orchestrator polling does not flood the output.
    /// </summary>
    public static IApplicationBuilder UseRequestLogging(this IApplicationBuilder app) =>
        app.UseSerilogRequestLogging(options =>
        {
            options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0} ms";
            options.GetLevel = (httpContext, _, exception) =>
                exception is not null || httpContext.Response.StatusCode >= 500 ? LogEventLevel.Error
                : httpContext.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase) ? LogEventLevel.Verbose
                : LogEventLevel.Information;
        });
}
