using Analytics.Api.Application;
using Analytics.Api.Endpoints;
using Analytics.Api.Infrastructure.Auth;
using Analytics.Api.Infrastructure.Inventory;
using Analytics.Api.Infrastructure.Messaging;
using Analytics.Api.Infrastructure.Persistence;
using BuildingBlocks.Messaging;
using BuildingBlocks.Observability;
using BuildingBlocks.ServiceClients;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

// F-68 (B-15): analytics-api. Composition root: user-token validation (booking-api's JWKS), persistence, the booking
// fact projection (RabbitMQ) and the inventory bootstrap (booking-api /internal/rooms). The broker and the inventory
// client are each on only when configured (P3); without them the reports read what is stored.
var builder = WebApplication.CreateBuilder(args);

builder.AddPlatformObservability("analytics-api");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<AnalyticsOptions>()
    .Bind(builder.Configuration.GetSection(AnalyticsOptions.SectionName))
    .Validate(o => TimeZoneInfo.TryFindSystemTimeZoneById(o.TimeZone, out _), "Analytics:TimeZone must be an IANA time zone id.")
    .ValidateOnStart();
builder.Services.AddSingleton(services => TimeZoneInfo.FindSystemTimeZoneById(services.GetRequiredService<IOptions<AnalyticsOptions>>().Value.TimeZone));

// Persistence: analytics_app, DML only (ADR 0018); the API never migrates.
builder.Services.AddDbContext<AnalyticsDbContext>(options => options.UseNpgsql(
    builder.Configuration.GetConnectionString("AnalyticsDb")
        ?? throw new InvalidOperationException("ConnectionStrings:AnalyticsDb is required.")));
builder.Services.AddScoped<IAnalyticsReader, AnalyticsReader>();
builder.Services.AddScoped<IBookingFactStore, BookingFactStore>();
builder.Services.AddScoped<IInventoryStore, InventoryStore>();
builder.Services.AddScoped<GetReports>();

builder.Services.AddAnalyticsAuth(builder.Configuration);

var health = builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
    .AddCheck<AnalyticsDatabaseHealthCheck>(AnalyticsDatabaseHealthCheck.Name, tags: ["ready"], timeout: TimeSpan.FromSeconds(3));

// Room inventory from booking-api: Kiota client, token only for the configured host, no retry/redirect handlers (D-15).
var bookingApi = builder.Configuration.GetSection(BookingApiOptions.SectionName).Get<BookingApiOptions>() ?? new BookingApiOptions();
if (!string.IsNullOrEmpty(bookingApi.ClientSecret))
{
    builder.Services.AddOptions<BookingApiOptions>()
        .Bind(builder.Configuration.GetSection(BookingApiOptions.SectionName))
        .Validate(o => o.BaseUrl.IsAbsoluteUri && !string.IsNullOrEmpty(o.ClientId), "BookingApi:BaseUrl (absolute) and BookingApi:ClientId are required.")
        .Validate(o => builder.Environment.IsDevelopment() || o.AllowDemoClientSecret || o.ClientSecret != BookingApiOptions.DemoClientSecret,
            "BookingApi:ClientSecret is the published demo secret outside Development; set your own, or BookingApi:AllowDemoClientSecret=true for a local demo.")
        .Validate(o => o.InventoryRefresh >= TimeSpan.FromSeconds(10) && o.InventoryRetry >= TimeSpan.FromSeconds(1), "BookingApi inventory intervals are too short.")
        .ValidateOnStart();
    builder.Services.AddHttpClient(nameof(ServiceTokenProvider), (services, http) =>
            http.Timeout = services.GetRequiredService<IOptions<BookingApiOptions>>().Value.Timeout)
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
    builder.Services.AddSingleton(services => new ServiceTokenProvider(
        services.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(ServiceTokenProvider)),
        services.GetRequiredService<IOptions<BookingApiOptions>>().Value,
        BookingApiOptions.Scope,
        services.GetRequiredService<TimeProvider>()));
    builder.Services.AddHttpClient<IRoomInventorySource, BookingRoomsClient>((services, http) =>
            http.Timeout = services.GetRequiredService<IOptions<BookingApiOptions>>().Value.Timeout)
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
    builder.Services.AddSingleton<InventoryStatus>();
    builder.Services.AddHostedService<RoomInventorySync>();
    health.AddCheck<InventoryHealthCheck>(InventoryHealthCheck.Name, failureStatus: HealthStatus.Degraded, tags: ["ready"]);
}

// Booking facts from booking events (ADR 0006).
var rabbit = builder.Configuration.GetSection(RabbitMqOptions.SectionName).Get<RabbitMqOptions>() ?? new RabbitMqOptions();
if (rabbit.Enabled)
{
    builder.Services.AddOptions<RabbitMqOptions>()
        .Bind(builder.Configuration.GetSection(RabbitMqOptions.SectionName))
        .Validate(o => !string.IsNullOrEmpty(o.Username), "RabbitMq:Username is required.")
        .ValidateOnStart();
    builder.Services.AddOptions<ConsumerOptions>().Bind(builder.Configuration.GetSection(ConsumerOptions.SectionName));
    builder.Services.AddSingleton(services => new RabbitMqConnection(services.GetRequiredService<IOptions<RabbitMqOptions>>(), "analytics-api"));
    builder.Services.AddSingleton(_ => AnalyticsTopology.Create());
    builder.Services.AddSingleton<ConsumerHostStatus>();
    builder.Services.AddScoped<IMessageHandler, BookingFactHandler>();
    builder.Services.AddHostedService<RabbitMqConsumerHost>();
    // Degraded, never Unhealthy: the reports keep working from the stored facts (P5).
    health.AddCheck<ConsumerHealthCheck>(ConsumerHealthCheck.Name, failureStatus: HealthStatus.Degraded, tags: ["ready"]);
}

builder.Services.AddAnalyticsRateLimit(builder.Configuration);
builder.Services.AddProblemDetails();

var app = builder.Build();
app.UseMiddleware<CorrelationMiddleware>();
app.UsePlatformRequestLogging();
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    // Business figures and refusals alike (the 401, 403 and 429 come from middleware): never cached.
    if (context.Request.Path.StartsWithSegments("/api/analytics", StringComparison.OrdinalIgnoreCase))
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
app.MapReportEndpoints();
// Probes are anonymous (the fallback policy would require a token) and never routed by the gateway.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") }).AllowAnonymous();
app.MapHealthChecks("/health/ready").AllowAnonymous();
await app.RunAsync();

/// <summary>Entry point; public so <c>WebApplicationFactory&lt;Program&gt;</c> can host the API in tests.</summary>
public partial class Program;
