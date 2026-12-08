using Booking.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Pricing.Api.Application;

namespace Pricing.Api.Infrastructure.Messaging;

/// <summary>
/// pricing-api's queues (<c>docs/api/asyncapi.yaml</c>, consumer <c>pricing</c>): the three booking events that change
/// occupancy, and from F-71 <c>pricing.loyalty-tier-changed.v1</c> (bound to <c>loyalty.events</c>) and
/// <c>pricing.guest-erased.v1</c> for the <c>MemberTiers</c> projection. <c>pricing.room-inventory-changed.v1</c> joins
/// once booking publishes that event.
/// </summary>
public static class PricingTopology
{
    public const string Consumer = "pricing";

    public static readonly IReadOnlyList<WorkQueueBinding> Queues =
    [
        new($"{Consumer}.{BookingEvents.CreatedRoutingKey}", BookingEvents.Exchange, BookingEvents.CreatedRoutingKey),
        new($"{Consumer}.{BookingEvents.DatesChangedRoutingKey}", BookingEvents.Exchange, BookingEvents.DatesChangedRoutingKey),
        new($"{Consumer}.{BookingEvents.CancelledRoutingKey}", BookingEvents.Exchange, BookingEvents.CancelledRoutingKey),
        new($"{Consumer}.{BookingEvents.GuestErasedRoutingKey}", BookingEvents.Exchange, BookingEvents.GuestErasedRoutingKey),
        new($"{Consumer}.{LoyaltyEvents.TierChangedRoutingKey}", LoyaltyEvents.Exchange, LoyaltyEvents.TierChangedRoutingKey),
    ];

    /// <summary>
    /// The one event type a <c>MemberTiers</c> queue takes, or null for an occupancy queue. A tier change arriving on the
    /// erasure queue (or the reverse) is refused, so only loyalty's exchange can move a tier.
    /// </summary>
    public static string? MemberEventType(string queue) => queue switch
    {
        $"{Consumer}.{LoyaltyEvents.TierChangedRoutingKey}" => LoyaltyEvents.TierChanged,
        $"{Consumer}.{BookingEvents.GuestErasedRoutingKey}" => BookingEvents.GuestErased,
        _ => null,
    };

    public static ConsumerTopology Create(IReadOnlyList<DelayTier>? delayTiers = null) => new(Consumer, Queues, delayTiers);
}

/// <summary>
/// Delivery -> projection: booking events to occupancy, tier changes and erasures to <c>MemberTiers</c> (by queue).
/// Both projections are idempotent by stream version (erasure by its tombstone), so no inbox table is needed.
/// </summary>
internal sealed partial class StayProjectionHandler(IStayStore stays, IMemberTierStore tiers, ILogger<StayProjectionHandler> logger) : IMessageHandler
{
    public async Task HandleAsync(ReceivedMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (PricingTopology.MemberEventType(message.Queue) is { } expectedType)
        {
            await HandleMemberAsync(message, expectedType, cancellationToken);
            return;
        }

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

    private async Task HandleMemberAsync(ReceivedMessage message, string expectedType, CancellationToken cancellationToken)
    {
        MemberEvent memberEvent;
        try
        {
            memberEvent = MemberEventReader.Read(message.Body, expectedType);
        }
        catch (UnprocessableEventException ex)
        {
            throw new PermanentMessageException(ex.Reason, ex.Message, ex.InnerException);
        }

        // Ids only in the logs: the guest id is a random public id, the tier is not logged.
        switch (memberEvent)
        {
            case MemberTierChanged changed:
                var applied = await tiers.ApplyAsync(changed.Change, cancellationToken);
                LogTierApplied(logger, changed.GuestId, changed.Change.StreamVersion, applied);
                break;
            case MemberErased erased:
                var erasedNow = await tiers.EraseAsync(erased.GuestId, cancellationToken);
                LogErased(logger, erased.GuestId, erasedNow);
                break;
            default:
                throw new PermanentMessageException("unknown_event_type", "This consumer does not handle the event type.", null);
        }
    }

    [LoggerMessage(EventId = 5403, Level = LogLevel.Debug, Message = "Stay of booking {BookingId} at version {StreamVersion} (applied: {Applied})")]
    private static partial void LogApplied(ILogger logger, Guid bookingId, int streamVersion, bool applied);

    [LoggerMessage(EventId = 5404, Level = LogLevel.Debug, Message = "Tier of member {GuestId} at version {StreamVersion} (applied: {Applied})")]
    private static partial void LogTierApplied(ILogger logger, Guid guestId, int streamVersion, bool applied);

    [LoggerMessage(EventId = 5405, Level = LogLevel.Information, Message = "Member {GuestId} erased from the tier projection (changed: {Changed})")]
    private static partial void LogErased(ILogger logger, Guid guestId, bool changed);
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
