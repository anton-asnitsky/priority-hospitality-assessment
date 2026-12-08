using BuildingBlocks.Messaging;
using BuildingBlocks.Observability;
using BuildingBlocks.ServiceClients;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Pricing.Api.Application;
using Pricing.Api.Domain;
using Pricing.Api.Endpoints;
using Pricing.Api.Infrastructure.Auth;
using Pricing.Api.Infrastructure.Inventory;
using Pricing.Api.Infrastructure.Messaging;
using Pricing.Api.Infrastructure.Persistence;

// F-53 (B-06): pricing-api. Composition root: rate card, persistence, the occupancy and member-tier projections
// (RabbitMQ), the inventory bootstrap (booking-api /internal/rooms) and, from F-71, token validation for member prices
// (booking-api's JWKS). Each adapter is on only when configured (P3).
var builder = WebApplication.CreateBuilder(args);

builder.AddPlatformObservability("pricing-api");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<PricingOptions>()
    .Bind(builder.Configuration.GetSection(PricingOptions.SectionName))
    .Validate(o => !o.Validate().Any(), "Pricing rate card is invalid: check BaseRate, Currency, MaxNights, Seasons and Occupancy.")
    .ValidateOnStart();

var rabbit = builder.Configuration.GetSection(RabbitMqOptions.SectionName).Get<RabbitMqOptions>() ?? new RabbitMqOptions();
var bookingApi = builder.Configuration.GetSection(BookingApiOptions.SectionName).Get<BookingApiOptions>() ?? new BookingApiOptions();
var occupancyRule = builder.Configuration.GetValue<bool>("Pricing:Occupancy:Enabled");
if (occupancyRule && (!rabbit.Enabled || string.IsNullOrEmpty(bookingApi.ClientSecret)))
{
    throw new OptionsValidationException(PricingOptions.SectionName, typeof(PricingOptions),
        ["Pricing:Occupancy:Enabled needs RabbitMq:Host (booking events) and BookingApi:ClientSecret (room inventory)."]);
}

var jwt = builder.Configuration.GetSection(JwtValidationOptions.SectionName).Get<JwtValidationOptions>() ?? new JwtValidationOptions();
var loyaltyRule = builder.Configuration.GetValue<bool>("Pricing:Loyalty:Enabled");
if (loyaltyRule && (!rabbit.Enabled || !jwt.Enabled))
{
    throw new OptionsValidationException(PricingOptions.SectionName, typeof(PricingOptions),
        ["Pricing:Loyalty:Enabled needs RabbitMq:Host (tier changes) and Jwt:JwksUrl (who may ask for a member price)."]);
}

// Persistence: pricing_app, DML only (ADR 0018); the API never migrates.
builder.Services.AddDbContext<PricingDbContext>(options => options.UseNpgsql(
    builder.Configuration.GetConnectionString("PricingDb")
        ?? throw new InvalidOperationException("ConnectionStrings:PricingDb is required.")));
builder.Services.AddScoped<IOccupancyReader, OccupancyReader>();
builder.Services.AddScoped<IStayStore, StayStore>();
builder.Services.AddScoped<IInventoryStore, InventoryStore>();
builder.Services.AddScoped<IMemberTierStore, MemberTierStore>();
builder.Services.AddScoped<GetQuote>();
builder.Services.AddHostedService<StayCleanup>();

var health = builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
    .AddCheck<PricingDatabaseHealthCheck>(PricingDatabaseHealthCheck.Name, tags: ["ready"], timeout: TimeSpan.FromSeconds(3));

// Room inventory from booking-api: Kiota client, token only for the configured host, no retry/redirect handlers (D-15).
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

// Occupancy projection from booking events (ADR 0006).
if (rabbit.Enabled)
{
    builder.Services.AddOptions<RabbitMqOptions>()
        .Bind(builder.Configuration.GetSection(RabbitMqOptions.SectionName))
        .Validate(o => !string.IsNullOrEmpty(o.Username), "RabbitMq:Username is required.")
        .ValidateOnStart();
    builder.Services.AddOptions<ConsumerOptions>().Bind(builder.Configuration.GetSection(ConsumerOptions.SectionName));
    builder.Services.AddSingleton(services => new RabbitMqConnection(services.GetRequiredService<IOptions<RabbitMqOptions>>(), "pricing-api"));
    builder.Services.AddSingleton(_ => PricingTopology.Create());
    builder.Services.AddSingleton<ConsumerHostStatus>();
    builder.Services.AddScoped<IMessageHandler, StayProjectionHandler>();
    builder.Services.AddHostedService<RabbitMqConsumerHost>();
    // Degraded, never Unhealthy: quotes keep working from the last known occupancy (P5).
    health.AddCheck<ConsumerHealthCheck>(ConsumerHealthCheck.Name, failureStatus: HealthStatus.Degraded, tags: ["ready"]);
}

// Member prices (F-71): without Jwt:JwksUrl no token is read and guestId never counts.
if (jwt.Enabled)
{
    builder.Services.AddPricingAuth();
}

builder.Services.AddQuoteRateLimit(builder.Configuration);
builder.Services.AddProblemDetails();

var app = builder.Build();
app.UseMiddleware<CorrelationMiddleware>();
app.UsePlatformRequestLogging();
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    await next(context);
});
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRateLimiter();
if (jwt.Enabled)
{
    app.UseAuthentication();
}

app.MapQuoteEndpoints();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") });
app.MapHealthChecks("/health/ready");
await app.RunAsync();

/// <summary>Entry point; public so <c>WebApplicationFactory&lt;Program&gt;</c> can host the API in tests.</summary>
public partial class Program;
