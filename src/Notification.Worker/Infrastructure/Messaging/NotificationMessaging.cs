using Booking.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Notification.Worker.Application;

namespace Notification.Worker.Infrastructure.Messaging;

/// <summary>
/// The worker's queues (<c>docs/api/asyncapi.yaml</c>, consumer <c>notification</c>): one per booking event it e-mails
/// about, and <c>notification.guest-erased.v1</c> (F-62) to purge its send log. <c>notification.loyalty-tier-changed.v1</c>
/// (F-71) is bound to <c>loyalty.events</c> for the tier upgrade e-mail.
/// </summary>
public static class NotificationTopology
{
    public const string Consumer = "notification";

    public static readonly IReadOnlyList<WorkQueueBinding> Queues =
    [
        new($"{Consumer}.{BookingEvents.CreatedRoutingKey}", BookingEvents.Exchange, BookingEvents.CreatedRoutingKey),
        new($"{Consumer}.{BookingEvents.DatesChangedRoutingKey}", BookingEvents.Exchange, BookingEvents.DatesChangedRoutingKey),
        new($"{Consumer}.{BookingEvents.CancelledRoutingKey}", BookingEvents.Exchange, BookingEvents.CancelledRoutingKey),
        new($"{Consumer}.{BookingEvents.GuestErasedRoutingKey}", BookingEvents.Exchange, BookingEvents.GuestErasedRoutingKey),
        new($"{Consumer}.{LoyaltyEvents.TierChangedRoutingKey}", LoyaltyEvents.Exchange, LoyaltyEvents.TierChangedRoutingKey),
    ];

    public static ConsumerTopology Create(IReadOnlyList<DelayTier>? delayTiers = null) => new(Consumer, Queues, delayTiers);
}

/// <summary>Adapter from a delivery to the use case; an unprocessable event becomes a dead-letter without retries.</summary>
internal sealed class NotificationMessageHandler(NotifyGuest notifyGuest, PurgeErasedGuest purgeErasedGuest) : IMessageHandler
{
    public async Task HandleAsync(ReceivedMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        WorkerEvent workerEvent;
        try
        {
            workerEvent = EnvelopeReader.ReadEvent(message.Body);
        }
        catch (UnprocessableEventException ex)
        {
            throw new PermanentMessageException(ex.Reason, ex.Message, ex.InnerException);
        }

        switch (workerEvent)
        {
            case BookingMail mail:
                await notifyGuest.HandleAsync(mail, cancellationToken);
                break;
            case GuestErasure erasure:
                await purgeErasedGuest.HandleAsync(erasure, cancellationToken);
                break;
            case TierUpgradeMail upgrade:
                await notifyGuest.HandleAsync(upgrade, cancellationToken);
                break;
            case IgnoredEvent:
                break;
            default:
                throw new PermanentMessageException("unknown_event_type", "This consumer does not handle the event type.", null);
        }
    }
}

/// <summary>Readiness: Degraded while the worker does not consume (broker down); messages wait in their queues (P5).</summary>
internal sealed class ConsumerHealthCheck(ConsumerHostStatus status) : IHealthCheck
{
    public const string Name = "rabbitmq-consumer";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(status.Consuming
            ? HealthCheckResult.Healthy("Consuming.")
            : new HealthCheckResult(context.Registration.FailureStatus, $"Not consuming ({status.LastError ?? "starting"})."));
}
