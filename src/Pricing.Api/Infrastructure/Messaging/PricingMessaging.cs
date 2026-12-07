using Booking.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Pricing.Api.Application;

namespace Pricing.Api.Infrastructure.Messaging;

/// <summary>
/// pricing-api's queues (<c>docs/api/asyncapi.yaml</c>, consumer <c>pricing</c>): the three booking events that change
/// occupancy. <c>pricing.room-inventory-changed.v1</c> joins once booking publishes that event,
/// <c>pricing.loyalty-tier-changed.v1</c> and <c>pricing.guest-erased.v1</c> with F-71.
/// </summary>
public static class PricingTopology
{
    public const string Consumer = "pricing";

    public static readonly IReadOnlyList<WorkQueueBinding> Queues =
    [
        new($"{Consumer}.{BookingEvents.CreatedRoutingKey}", BookingEvents.Exchange, BookingEvents.CreatedRoutingKey),
        new($"{Consumer}.{BookingEvents.DatesChangedRoutingKey}", BookingEvents.Exchange, BookingEvents.DatesChangedRoutingKey),
        new($"{Consumer}.{BookingEvents.CancelledRoutingKey}", BookingEvents.Exchange, BookingEvents.CancelledRoutingKey),
    ];

    public static ConsumerTopology Create(IReadOnlyList<DelayTier>? delayTiers = null) => new(Consumer, Queues, delayTiers);
}

/// <summary>Delivery -> occupancy projection. Idempotent by stream version, so no inbox table is needed.</summary>
internal sealed partial class StayProjectionHandler(IStayStore stays, ILogger<StayProjectionHandler> logger) : IMessageHandler
{
    public async Task HandleAsync(ReceivedMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        StayChange change;
        try
        {
            change = BookingEventReader.Read(message.Body);
        }
        catch (UnprocessableEventException ex)
        {
            throw new PermanentMessageException(ex.Reason, ex.Message, ex.InnerException);
        }

        var applied = await stays.ApplyAsync(change, cancellationToken);
        LogApplied(logger, change.BookingId, change.StreamVersion, applied);
    }

    [LoggerMessage(EventId = 5403, Level = LogLevel.Debug, Message = "Stay of booking {BookingId} at version {StreamVersion} (applied: {Applied})")]
    private static partial void LogApplied(ILogger logger, Guid bookingId, int streamVersion, bool applied);
}

/// <summary>Readiness: Degraded while not consuming (broker down); quotes still work from the last known occupancy.</summary>
internal sealed class ConsumerHealthCheck(ConsumerHostStatus status) : IHealthCheck
{
    public const string Name = "rabbitmq-consumer";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(status.Consuming
            ? HealthCheckResult.Healthy("Consuming.")
            : new HealthCheckResult(context.Registration.FailureStatus, $"Not consuming ({status.LastError ?? "starting"})."));
}
