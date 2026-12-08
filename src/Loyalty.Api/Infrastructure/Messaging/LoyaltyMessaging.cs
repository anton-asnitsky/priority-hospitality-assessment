using Booking.Contracts;
using BuildingBlocks.Messaging;
using Loyalty.Api.Application;
using Loyalty.Api.Infrastructure.Persistence;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Loyalty.Api.Infrastructure.Messaging;

/// <summary>
/// loyalty-api's queues (<c>docs/api/asyncapi.yaml</c>, consumer <c>loyalty</c>): the three booking events and
/// <c>guest-erased.v1</c> (ADR 0015).
/// </summary>
public static class LoyaltyTopology
{
    public const string Consumer = "loyalty";

    public static readonly IReadOnlyList<WorkQueueBinding> Queues =
    [
        new($"{Consumer}.{BookingEvents.CreatedRoutingKey}", BookingEvents.Exchange, BookingEvents.CreatedRoutingKey),
        new($"{Consumer}.{BookingEvents.DatesChangedRoutingKey}", BookingEvents.Exchange, BookingEvents.DatesChangedRoutingKey),
        new($"{Consumer}.{BookingEvents.CancelledRoutingKey}", BookingEvents.Exchange, BookingEvents.CancelledRoutingKey),
        new($"{Consumer}.{BookingEvents.GuestErasedRoutingKey}", BookingEvents.Exchange, BookingEvents.GuestErasedRoutingKey),
    ];

    public static ConsumerTopology Create(IReadOnlyList<DelayTier>? delayTiers = null) => new(Consumer, Queues, delayTiers);
}

/// <summary>
/// Delivery -> use case. Malformed events dead-letter at once; a concurrent write to the same member or booking is
/// transient, so the host retries it on fresh rows.
/// </summary>
internal sealed partial class LoyaltyMessageHandler(
    AccruePoints accrue, EraseMember erase, CorrelationScope correlation, ILogger<LoyaltyMessageHandler> logger) : IMessageHandler
{
    public async Task HandleAsync(ReceivedMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        LoyaltyEvent loyaltyEvent;
        try
        {
            loyaltyEvent = BookingEventReader.Read(message.Body);
        }
        catch (UnprocessableEventException ex)
        {
            throw new PermanentMessageException(ex.Reason, ex.Message, ex.InnerException);
        }

        correlation.Id = message.CorrelationId;
        switch (loyaltyEvent)
        {
            case BookingPointsEvent points:
                var applied = await accrue.HandleAsync(points.Change, cancellationToken);
                LogApplied(logger, points.Change.BookingId, points.Change.StreamVersion, applied);
                break;
            case GuestErasureEvent erasure:
                await erase.HandleAsync(erasure.GuestId, erasure.ErasedAt, cancellationToken);
                break;
            default:
                throw new PermanentMessageException("unknown_event_type", "This consumer does not handle the event type.", null);
        }
    }

    [LoggerMessage(EventId = 7104, Level = LogLevel.Debug, Message = "Points of booking {BookingId} at version {StreamVersion} (applied: {Applied})")]
    private static partial void LogApplied(ILogger logger, Guid bookingId, int streamVersion, bool applied);
}

/// <summary>Readiness: Degraded while not consuming (broker down); reads keep working from the stored ledger.</summary>
internal sealed class ConsumerHealthCheck(ConsumerHostStatus status) : IHealthCheck
{
    public const string Name = "rabbitmq-consumer";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(status.Consuming
            ? HealthCheckResult.Healthy("Consuming.")
            : new HealthCheckResult(context.Registration.FailureStatus, $"Not consuming ({status.LastError ?? "starting"})."));
}

/// <summary>Readiness: Degraded while the outbox relay cannot publish; tier changes wait in the outbox.</summary>
internal sealed class OutboxRelayHealthCheck(OutboxRelayStatus status) : IHealthCheck
{
    public const string Name = "rabbitmq-outbox";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(status.LastError is null
            ? HealthCheckResult.Healthy("Publishing.")
            : new HealthCheckResult(context.Registration.FailureStatus, "The last publish failed."));
}

/// <summary>
/// Runs <see cref="PostMaturedPoints"/> every <see cref="LoyaltyOptions.PostingInterval"/>: members whose stays ended
/// get their pending points posted and their tier re-evaluated. Several replicas may run it; a member is then
/// recomputed twice at worst, and the <c>xmin</c> check lets only one of them write.
/// </summary>
internal sealed partial class PointsPostingJob(
    IServiceScopeFactory scopes, IOptions<LoyaltyOptions> options, TimeProvider time, ILogger<PointsPostingJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(settings.PostingBatchSize, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // The database is down or not migrated yet: try again on the next pass.
                LogPassFailed(logger, ex);
            }

            try
            {
                await Task.Delay(settings.PostingInterval, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <returns>How many members were posted.</returns>
    public async Task<int> RunOnceAsync(int batchSize, CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            due = await scope.ServiceProvider.GetRequiredService<PostMaturedPoints>().DueAsync(batchSize, cancellationToken);
        }

        var posted = 0;
        foreach (var guestId in due)
        {
            await using var scope = scopes.CreateAsyncScope();
            try
            {
                if (await scope.ServiceProvider.GetRequiredService<PostMaturedPoints>().PostAsync(guestId, cancellationToken))
                {
                    posted++;
                }
            }
            catch (ConcurrentUpdateException)
            {
                // An event recomputed the member at the same time; whatever is still due comes back next pass.
            }
        }

        if (posted > 0)
        {
            LogPosted(logger, posted);
        }

        return posted;
    }

    [LoggerMessage(EventId = 7105, Level = LogLevel.Information, Message = "Posted the points of {Count} members whose stays ended")]
    private static partial void LogPosted(ILogger logger, int count);

    [LoggerMessage(EventId = 7106, Level = LogLevel.Warning, Message = "Points posting pass failed; retrying on the next pass")]
    private static partial void LogPassFailed(ILogger logger, Exception exception);
}
