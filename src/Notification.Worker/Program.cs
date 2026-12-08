using BuildingBlocks.Messaging;
using BuildingBlocks.ServiceClients;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Notification.Worker.Application;
using Notification.Worker.Infrastructure.Contacts;
using Notification.Worker.Infrastructure.Email;
using Notification.Worker.Infrastructure.Messaging;
using Notification.Worker.Infrastructure.Persistence;
using Serilog;
using Serilog.Formatting.Compact;

// F-52 (B-07): notification-worker. Composition root: options, persistence, the booking-api contact client, SMTP and
// the RabbitMQ consumer host. HTTP serves /health/* only.
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("service.name", "notification-worker")
    .WriteTo.Console(new CompactJsonFormatter()));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<NotificationOptions>()
    .Bind(builder.Configuration.GetSection(NotificationOptions.SectionName))
    .Validate(o => o.EffectiveLanguages.All(EmailComposer.SupportedLanguages.Contains), "Notification:Languages may list only en and he.")
    .ValidateOnStart();
builder.Services.AddOptions<SmtpOptions>()
    .Bind(builder.Configuration.GetSection(SmtpOptions.SectionName))
    .Validate(o => !string.IsNullOrWhiteSpace(o.Host) && o.Port is > 0 and < 65536, "Smtp:Host and Smtp:Port are required.")
    .ValidateOnStart();
builder.Services.AddOptions<BookingApiOptions>()
    .Bind(builder.Configuration.GetSection(BookingApiOptions.SectionName))
    .Validate(o => o.BaseUrl.IsAbsoluteUri && !string.IsNullOrEmpty(o.ClientId) && !string.IsNullOrEmpty(o.ClientSecret),
        "BookingApi:BaseUrl (absolute), BookingApi:ClientId and BookingApi:ClientSecret are required.")
    .Validate(o => builder.Environment.IsDevelopment() || o.AllowDemoClientSecret || o.ClientSecret != BookingApiOptions.DemoClientSecret,
        "BookingApi:ClientSecret is the published demo secret outside Development; set your own, or BookingApi:AllowDemoClientSecret=true for a local demo.")
    .ValidateOnStart();
builder.Services.AddOptions<RabbitMqOptions>()
    .Bind(builder.Configuration.GetSection(RabbitMqOptions.SectionName))
    .Validate(o => o.Enabled && !string.IsNullOrEmpty(o.Username), "RabbitMq:Host and RabbitMq:Username are required: the worker exists to consume.")
    .ValidateOnStart();
builder.Services.AddOptions<ConsumerOptions>().Bind(builder.Configuration.GetSection(ConsumerOptions.SectionName));

// Persistence: notification_app, DML only (ADR 0018); the worker never migrates.
builder.Services.AddDbContext<NotificationDbContext>(options => options.UseNpgsql(
    builder.Configuration.GetConnectionString("NotificationDb")
        ?? throw new InvalidOperationException("ConnectionStrings:NotificationDb is required.")));
builder.Services.AddScoped<INotificationStore, NotificationStore>();
builder.Services.AddHostedService<InboxCleanup>();

// booking-api contact lookup: Kiota client, token only for the configured host, no retry/redirect handlers (D-15).
builder.Services.AddHttpClient(nameof(ServiceTokenProvider), (services, http) =>
        http.Timeout = services.GetRequiredService<IOptions<BookingApiOptions>>().Value.Timeout)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
// One provider per process: the cached token is shared by every message.
builder.Services.AddSingleton(services => new ServiceTokenProvider(
    services.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(ServiceTokenProvider)),
    services.GetRequiredService<IOptions<BookingApiOptions>>().Value,
    BookingApiOptions.Scope,
    services.GetRequiredService<TimeProvider>()));
builder.Services.AddHttpClient<IGuestContactClient, BookingContactClient>((services, http) =>
        http.Timeout = services.GetRequiredService<IOptions<BookingApiOptions>>().Value.Timeout)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });

builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<NotifyGuest>();
builder.Services.AddScoped<PurgeErasedGuest>();

// RabbitMQ consumer host (ADR 0006).
builder.Services.AddSingleton(services => new RabbitMqConnection(services.GetRequiredService<IOptions<RabbitMqOptions>>(), "notification-worker"));
builder.Services.AddSingleton(_ => NotificationTopology.Create());
builder.Services.AddSingleton<ConsumerHostStatus>();
builder.Services.AddScoped<IMessageHandler, NotificationMessageHandler>();
builder.Services.AddHostedService<RabbitMqConsumerHost>();

builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
    .AddCheck<NotificationDatabaseHealthCheck>(NotificationDatabaseHealthCheck.Name, tags: ["ready"], timeout: TimeSpan.FromSeconds(3))
    // Degraded, never Unhealthy: without the broker nothing is lost, messages wait in their queues (P5).
    .AddCheck<ConsumerHealthCheck>(ConsumerHealthCheck.Name, failureStatus: HealthStatus.Degraded, tags: ["ready"]);

var app = builder.Build();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") });
app.MapHealthChecks("/health/ready");
await app.RunAsync();

/// <summary>Entry point; public so <c>WebApplicationFactory&lt;Program&gt;</c> can host the worker in tests.</summary>
public partial class Program;
