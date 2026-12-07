using Booking.Contracts;
using BuildingBlocks.Messaging;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Notification.Worker.Application;

namespace Notification.Worker.Infrastructure.Messaging;

/// <summary>
/// The worker's queues (<c>docs/api/asyncapi.yaml</c>, consumer <c>notification</c>): one per booking event it e-mails
/// about. <c>notification.guest-erased.v1</c> (F-62) and <c>notification.loyalty-tier-changed.v1</c> (F-71) join with
/// those features.
/// </summary>
public static class NotificationTopology
{
    public const string Consumer = "notification";

    public static readonly IReadOnlyList<WorkQueueBinding> Queues =
    [
        new($"{Consumer}.{BookingEvents.CreatedRoutingKey}", BookingEvents.Exchange, BookingEvents.CreatedRoutingKey),
        new($"{Consumer}.{BookingEvents.DatesChangedRoutingKey}", BookingEvents.Exchange, BookingEvents.DatesChangedRoutingKey),
        new($"{Consumer}.{BookingEvents.CancelledRoutingKey}", BookingEvents.Exchange, BookingEvents.CancelledRoutingKey),
    ];

    public static ConsumerTopology Create(IReadOnlyList<DelayTier>? delayTiers = null) => new(Consumer, Queues, delayTiers);
}

/// <summary>Adapter from a delivery to the use case; an unprocessable event becomes a dead-letter without retries.</summary>
internal sealed class NotificationMessageHandler(NotifyGuest notifyGuest) : IMessageHandler
{
    public async Task HandleAsync(ReceivedMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        BookingMail mail;
        try
        {
            mail = EnvelopeReader.Read(message.Body);
        }
        catch (UnprocessableEventException ex)
        {
            throw new PermanentMessageException(ex.Reason, ex.Message, ex.InnerException);
        }

        await notifyGuest.HandleAsync(mail, cancellationToken);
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
