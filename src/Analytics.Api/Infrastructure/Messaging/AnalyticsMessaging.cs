using Analytics.Api.Application;
using Booking.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Analytics.Api.Infrastructure.Messaging;

/// <summary>
/// analytics-api's queues (<c>docs/api/asyncapi.yaml</c>, consumer <c>analytics</c>): the three booking events.
/// <c>analytics.room-inventory-changed.v1</c> joins once booking publishes that event; until then the inventory is
/// reloaded from booking-api (<see cref="Inventory.RoomInventorySync"/>), as in pricing-api.
/// </summary>
public static class AnalyticsTopology
{
    public const string Consumer = "analytics";

    public static readonly IReadOnlyList<WorkQueueBinding> Queues =
    [
        new($"{Consumer}.{BookingEvents.CreatedRoutingKey}", BookingEvents.Exchange, BookingEvents.CreatedRoutingKey),
        new($"{Consumer}.{BookingEvents.DatesChangedRoutingKey}", BookingEvents.Exchange, BookingEvents.DatesChangedRoutingKey),
        new($"{Consumer}.{BookingEvents.CancelledRoutingKey}", BookingEvents.Exchange, BookingEvents.CancelledRoutingKey),
    ];

    public static ConsumerTopology Create(IReadOnlyList<DelayTier>? delayTiers = null) => new(Consumer, Queues, delayTiers);
}

/// <summary>Delivery -> booking fact. Idempotent by stream version, so no inbox table is needed.</summary>
internal sealed partial class BookingFactHandler(IBookingFactStore facts, ILogger<BookingFactHandler> logger) : IMessageHandler
{
    public async Task HandleAsync(ReceivedMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        Domain.BookingChange change;
        try
        {
            change = BookingEventReader.Read(message.Body);
        }
        catch (UnprocessableEventException ex)
        {
            throw new PermanentMessageException(ex.Reason, ex.Message, ex.InnerException);
        }

        var applied = await facts.ApplyAsync(change, cancellationToken);
        LogApplied(logger, change.BookingId, change.StreamVersion, applied);
    }

    [LoggerMessage(EventId = 6803, Level = LogLevel.Debug, Message = "Fact of booking {BookingId} at version {StreamVersion} (applied: {Applied})")]
    private static partial void LogApplied(ILogger logger, Guid bookingId, int streamVersion, bool applied);
}

/// <summary>Readiness: Degraded while not consuming (broker down); the reports still work from the stored facts.</summary>
internal sealed class ConsumerHealthCheck(ConsumerHostStatus status) : IHealthCheck
{
    public const string Name = "rabbitmq-consumer";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(status.Consuming
            ? HealthCheckResult.Healthy("Consuming.")
            : new HealthCheckResult(context.Registration.FailureStatus, $"Not consuming ({status.LastError ?? "starting"})."));
}
