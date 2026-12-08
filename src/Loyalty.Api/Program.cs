using BuildingBlocks.Messaging;
using BuildingBlocks.Observability;
using Loyalty.Api.Application;
using Loyalty.Api.Endpoints;
using Loyalty.Api.Infrastructure.Auth;
using Loyalty.Api.Infrastructure.Messaging;
using Loyalty.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

// F-71 (B-09): loyalty-api. Composition root: user-token validation (booking-api's JWKS), persistence, the points
// ledger fed by booking events (RabbitMQ consumer), tier changes published through its own outbox, and the daily
// posting of ended stays. Without a broker (P3) the API still serves what is stored.
var builder = WebApplication.CreateBuilder(args);

builder.AddPlatformObservability("loyalty-api");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<LoyaltyOptions>()
    .Bind(builder.Configuration.GetSection(LoyaltyOptions.SectionName))
    .Validate(o => TimeZoneInfo.TryFindSystemTimeZoneById(o.TimeZone, out _), "Loyalty:TimeZone must be an IANA time zone id.")
    .Validate(o => o.PostingInterval >= TimeSpan.FromSeconds(1) && o.PostingBatchSize is >= 1 and <= 1000, "Loyalty posting settings are out of range.")
    .ValidateOnStart();
builder.Services.AddSingleton(services => new HotelClock(
    services.GetRequiredService<TimeProvider>(),
    TimeZoneInfo.FindSystemTimeZoneById(services.GetRequiredService<IOptions<LoyaltyOptions>>().Value.TimeZone)));

// Persistence: loyalty_app (ADR 0018); the API never migrates.
builder.Services.AddDbContext<LoyaltyDbContext>(options => options.UseNpgsql(
    builder.Configuration.GetConnectionString("LoyaltyDb")
        ?? throw new InvalidOperationException("ConnectionStrings:LoyaltyDb is required.")));
builder.Services.AddScoped<CorrelationScope>();
builder.Services.AddScoped<ILoyaltyStore, LoyaltyStore>();
builder.Services.AddScoped<ILoyaltyReader, LoyaltyReader>();
builder.Services.AddScoped<AccruePoints>();
builder.Services.AddScoped<PostMaturedPoints>();
builder.Services.AddScoped<EraseMember>();
builder.Services.AddScoped<AdjustPoints>();
builder.Services.AddScoped<MemberQueries>();
builder.Services.AddHostedService<PointsPostingJob>();

builder.Services.AddLoyaltyAuth(builder.Configuration);

var health = builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
    .AddCheck<LoyaltyDatabaseHealthCheck>(LoyaltyDatabaseHealthCheck.Name, tags: ["ready"], timeout: TimeSpan.FromSeconds(3));

// Booking events in, tier changes out (ADR 0006).
var rabbit = builder.Configuration.GetSection(RabbitMqOptions.SectionName).Get<RabbitMqOptions>() ?? new RabbitMqOptions();
builder.Services.AddSingleton(new OutboxSwitch(rabbit.Enabled));
if (rabbit.Enabled)
{
    builder.Services.AddOptions<RabbitMqOptions>()
        .Bind(builder.Configuration.GetSection(RabbitMqOptions.SectionName))
        .Validate(o => !string.IsNullOrEmpty(o.Username), "RabbitMq:Username is required.")
        .ValidateOnStart();
    builder.Services.AddOptions<ConsumerOptions>().Bind(builder.Configuration.GetSection(ConsumerOptions.SectionName));
    builder.Services.Configure<OutboxOptions>(builder.Configuration.GetSection(OutboxOptions.SectionName));
    builder.Services.AddSingleton(services => new RabbitMqConnection(services.GetRequiredService<IOptions<RabbitMqOptions>>(), "loyalty-api"));
    builder.Services.AddSingleton(_ => LoyaltyTopology.Create());
    builder.Services.AddSingleton<ConsumerHostStatus>();
    builder.Services.AddScoped<IMessageHandler, LoyaltyMessageHandler>();
    builder.Services.AddHostedService<RabbitMqConsumerHost>();
    builder.Services.AddSingleton<RabbitMqPublisher>();
    builder.Services.AddSingleton<OutboxRelayStatus>();
    builder.Services.AddHostedService<OutboxRelay>();
    // Degraded, never Unhealthy: reads keep working, booking events wait in their queues, tier changes in the outbox.
    health.AddCheck<ConsumerHealthCheck>(ConsumerHealthCheck.Name, failureStatus: HealthStatus.Degraded, tags: ["ready"]);
    health.AddCheck<OutboxRelayHealthCheck>(OutboxRelayHealthCheck.Name, failureStatus: HealthStatus.Degraded, tags: ["ready"]);
}

builder.Services.AddLoyaltyRateLimit(builder.Configuration);
builder.Services.AddProblemDetails();

var app = builder.Build();
app.UseMiddleware<CorrelationMiddleware>();
app.UsePlatformRequestLogging();
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    // Balances are personal data; refusals (401, 403, 429 from middleware) alike: never cached.
    if (context.Request.Path.StartsWithSegments("/api/loyalty", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Headers.CacheControl = "no-store";
    }

    await next(context);
});
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapLoyaltyEndpoints();
// Probes are anonymous (the fallback policy would require a token) and never routed by the gateway.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") }).AllowAnonymous();
app.MapHealthChecks("/health/ready").AllowAnonymous();
await app.RunAsync();

/// <summary>Entry point; public so <c>WebApplicationFactory&lt;Program&gt;</c> can host the API in tests.</summary>
public partial class Program;
