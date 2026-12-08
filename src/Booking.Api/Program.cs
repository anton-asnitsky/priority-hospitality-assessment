using System.Text.Json.Serialization;
using Booking.Api.Auth;
using Booking.Api.Docs;
using Booking.Api.Edge;
using Booking.Api.Errors;
using Booking.Api.Internal;
using Booking.Api.Observability;
using Booking.Api.Realtime;
using Booking.Application;
using Booking.Application.Abstractions;
using Booking.Infrastructure;
using Booking.Infrastructure.Caching;
using Booking.Infrastructure.Health;
using Booking.Infrastructure.Messaging;
using Booking.Infrastructure.ReadModels;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

// F-55: `projections rebuild|verify` is an operator command, not the API (ADR 0007).
if (await ReadModelCommand.TryRunAsync(args, Console.Out, CancellationToken.None) is { } exitCode)
{
    Environment.ExitCode = exitCode;
    return;
}

var builder = WebApplication.CreateBuilder(args);

// Structured JSON logs with the correlation id on every line (F-42).
builder.AddJsonLogging();
builder.Services.AddCorrelationId();
builder.Services.AddTrustedProxies(builder.Configuration);

builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration)
    .AddMockAuthentication(builder.Configuration, builder.Environment)
    // F-52: client-credentials service tokens for /internal/* (ADR 0014 section 6).
    .AddServiceAuthentication(builder.Configuration, builder.Environment);
// F-71: booking-api's own token for member prices from pricing-api (used only when PricingService:BaseUrl is set).
builder.Services.AddSingleton<Booking.Infrastructure.Pricing.IPricingServiceToken, Booking.Api.Internal.PricingServiceToken>();

// F-66: SignalR hub /hubs/bookings; the notifier pushes committed booking changes to it.
builder.Services.AddRealtime(builder.Configuration);
if (MessagingSetup.UsesMessaging(builder.Configuration))
{
    // Degraded, never Unhealthy: without the push consumer bookings work and clients catch up on reconnect (P5).
    builder.Services.AddHealthChecks().AddCheck<Booking.Infrastructure.Realtime.RealtimeConsumerHealthCheck>(
        Booking.Infrastructure.Realtime.RealtimeConsumerHealthCheck.Name, failureStatus: HealthStatus.Degraded, tags: ["ready"]);
}

// Errors are RFC 9457 ProblemDetails with code + traceId and no exception details (F-17).
builder.Services.AddApiErrorHandling();
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        // Enums travel as their names ("Guest", "Deluxe", "Confirmed"), as the OpenAPI contract defines them.
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        // Malformed JSON is reported without the serializer's message (it names .NET types and positions).
        options.AllowInputFormatterExceptionMessages = false;
    });

// Liveness is the process alone; readiness adds the database, so an orchestrator keeps traffic away
// while PostgreSQL is unreachable or not migrated, without restarting the API (F-34).
builder.Services.AddSingleton<BookingDatabaseHealthCheck>();
builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
    .AddCheck<BookingDatabaseHealthCheck>(BookingDatabaseHealthCheck.Name, tags: ["ready"], timeout: TimeSpan.FromSeconds(3));
if (CachingSetup.UsesRedis(builder.Configuration))
{
    // Degraded, never Unhealthy: without Redis the search is slower but correct (ADR 0013, P5).
    builder.Services.AddHealthChecks().AddCheck<RedisCacheHealthCheck>(
        RedisCacheHealthCheck.Name, failureStatus: HealthStatus.Degraded, tags: ["ready"], timeout: TimeSpan.FromSeconds(1));
}
if (MessagingSetup.UsesMessaging(builder.Configuration))
{
    // Degraded, never Unhealthy: events wait in the outbox while RabbitMQ is down (ADR 0006, P5).
    builder.Services.AddHealthChecks().AddCheck<OutboxRelayHealthCheck>(
        OutboxRelayHealthCheck.Name, failureStatus: HealthStatus.Degraded, tags: ["ready"]);
}

var app = builder.Build();

// Fail at start-up when the hotel time zone is missing or unknown (D-09), not on the first request.
app.Services.GetRequiredService<IHotelClock>();

// Before anything reads the client address (logs, rate limits): only a trusted proxy may set it (ADR 0016, F-46).
app.UseForwardedHeaders();

// Then: every response, error and log line of the request carries X-Correlation-ID (F-42).
app.UseCorrelationId();
app.UseRequestLogging();

app.UseExceptionHandler();
app.UseStatusCodePages();

// Swagger UI over the approved contract: Development, or ApiDocs:Enabled=true (F-31, F-40).
app.UseApiDocs();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") }).AllowAnonymous();
app.MapHealthChecks("/health/ready").AllowAnonymous();
app.MapControllers();
app.MapRealtime();

await app.RunAsync();

/// <summary>Entry point; public so <c>WebApplicationFactory&lt;Program&gt;</c> can host the API in tests.</summary>
public partial class Program;
