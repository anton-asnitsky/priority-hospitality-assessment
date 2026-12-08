using BuildingBlocks.Observability;

namespace Booking.Api.Observability;

/// <summary>
/// F-42 (B-05, ADR 0012 / D-18): Serilog writes compact JSON (CLEF) to stdout, one object per line. Application code
/// keeps logging through <c>ILogger&lt;T&gt;</c> and <c>[LoggerMessage]</c>. Every event carries <c>correlation.id</c>
/// from the <c>LogContext</c> and the service name. Levels come from the <c>Serilog</c> configuration section.
/// F-64: the shared <see cref="PlatformObservability"/> setup adds the OTLP log sink, traces and metrics when
/// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set.
/// </summary>
public static class LoggingSetup
{
    public const string ServiceName = "booking-api";

    public static WebApplicationBuilder AddJsonLogging(this WebApplicationBuilder builder) =>
        builder.AddPlatformObservability(ServiceName);

    /// <inheritdoc cref="PlatformObservability.UsePlatformRequestLogging"/>
    public static IApplicationBuilder UseRequestLogging(this IApplicationBuilder app) => app.UsePlatformRequestLogging();
}
