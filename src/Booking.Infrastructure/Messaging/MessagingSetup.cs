using BuildingBlocks.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Booking.Infrastructure.Messaging;

/// <summary>
/// F-52 wiring (ADR 0006). Messaging is on only when <c>RabbitMq:Host</c> is set (P3): then the outbox writer joins
/// every save and the relay runs in the API process. Off, nothing is enqueued and the API needs no broker.
/// </summary>
public static class MessagingSetup
{
    /// <summary>AMQP <c>connection_name</c>, visible in the management UI.</summary>
    public const string ClientName = "booking-api";

    public static bool UsesMessaging(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return !string.IsNullOrWhiteSpace(configuration[$"{RabbitMqOptions.SectionName}:Host"]);
    }

    public static IServiceCollection AddOutboxMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (!UsesMessaging(configuration))
        {
            return services;
        }

        services.TryAddSingleton(TimeProvider.System);
        services.Configure<RabbitMqOptions>(configuration.GetSection(RabbitMqOptions.SectionName));
        services.Configure<OutboxOptions>(configuration.GetSection(OutboxOptions.SectionName));
        services.AddSingleton(provider => new RabbitMqConnection(provider.GetRequiredService<IOptions<RabbitMqOptions>>(), ClientName));
        services.AddSingleton<RabbitMqPublisher>();
        services.AddSingleton<OutboxRelayStatus>();
        services.AddScoped<OutboxWriter>();
        services.AddHostedService<OutboxRelay>();
        return services;
    }
}

/// <summary>
/// Readiness: Degraded while the relay cannot publish. Never Unhealthy: bookings still commit and their events wait
/// in the outbox until the broker is back (P5).
/// </summary>
public sealed class OutboxRelayHealthCheck(OutboxRelayStatus status) : IHealthCheck
{
    public const string Name = "rabbitmq";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(status.LastError is null
            ? HealthCheckResult.Healthy("Outbox relay publishing.")
            : HealthCheckResult.Degraded("Outbox relay cannot publish; events wait in the outbox."));
}
