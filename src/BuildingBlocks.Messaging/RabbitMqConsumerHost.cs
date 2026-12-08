using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace BuildingBlocks.Messaging;

/// <summary>A delivery as a consumer's handler sees it. <see cref="Body"/> is the envelope JSON.</summary>
public sealed record ReceivedMessage(
    string Queue,
    string RoutingKey,
    string? MessageId,
    string? CorrelationId,
    int RetryCount,
    ReadOnlyMemory<byte> Body);

/// <summary>
/// One consumer use case per service (ADR 0006 <c>IIntegrationEventHandler</c>): resolved in a new DI scope per
/// delivery. Returning acks the message. <see cref="PermanentMessageException"/> sends it straight to the dead-letter
/// queue; any other exception is retried in-process, then through the delay tiers, then dead-lettered.
/// </summary>
public interface IMessageHandler
{
    Task HandleAsync(ReceivedMessage message, CancellationToken cancellationToken);
}

/// <summary>A message that can never succeed (malformed envelope, unknown event type): no retry, dead-letter at once.</summary>
public sealed class PermanentMessageException : Exception
{
    public PermanentMessageException()
        : this("unprocessable", "The message cannot be processed.")
    {
    }

    public PermanentMessageException(string message)
        : this("unprocessable", message)
    {
    }

    public PermanentMessageException(string message, Exception innerException)
        : this("unprocessable", message, innerException)
    {
    }

    public PermanentMessageException(string reason, string message, Exception? innerException = null)
        : base(message, innerException) => Reason = reason;

    /// <summary>Fixed reason code for <c>x-failure-reason</c>, e.g. <c>schema_invalid</c>; never data from the message.</summary>
    public string Reason { get; } = "unprocessable";
}

/// <summary><c>Consumer:*</c> settings of the consumer host (ADR 0006).</summary>
public sealed class ConsumerOptions
{
    public const string SectionName = "Consumer";

    public ushort Prefetch { get; set; } = 16;

    /// <summary>Attempts inside one delivery before the message goes to the next delay tier.</summary>
    public int InProcessAttempts { get; set; } = 3;

    public TimeSpan InProcessBackoff { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Wait before connecting again after the broker was unreachable at start-up.</summary>
    public TimeSpan ReconnectDelay { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>What readiness reports: whether the host consumes, and the last connection error.</summary>
public sealed class ConsumerHostStatus
{
    private volatile bool _consuming;
    private volatile string? _lastError;

    public bool Consuming => _consuming;

    public string? LastError => _lastError;

    internal void Started()
    {
        _consuming = true;
        _lastError = null;
    }

    internal void Stopped(string error)
    {
        _consuming = false;
        _lastError = error;
    }
}

/// <summary>
/// F-52 (ADR 0006 "Consumer"): declares the consumer's topology, consumes its work queues with manual acks and
/// prefetch, and runs <see cref="IMessageHandler"/> for each delivery inside a <c>message.handle</c> activity that
/// continues the producer's trace (<c>traceparent</c>) with <c>correlation.id</c> in the log scope. Failures: a few
/// in-process attempts with backoff and jitter, then the message is republished (publisher confirms) to the next
/// <c>{consumer}.delay.*</c> tier with <c>x-retry-count</c> + 1, then to <c>{consumer}.dlx</c> with
/// <c>x-failure-reason</c> (reason code and exception type only, T-40), and only then acked. If republishing fails
/// the delivery is nacked and requeued, so a message is never lost. The broker connection recovers automatically.
/// </summary>
public sealed partial class RabbitMqConsumerHost(
    RabbitMqConnection connection,
    ConsumerTopology topology,
    IServiceScopeFactory scopes,
    IOptions<ConsumerOptions> options,
    ConsumerHostStatus status,
    ILogger<RabbitMqConsumerHost> logger) : BackgroundService
{
    public static readonly ActivitySource ActivitySource = new("BuildingBlocks.Messaging");

    private IChannel? _consumeChannel;
    private IChannel? _publishChannel;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        while (!stoppingToken.IsCancellationRequested)
        {
            var channelLost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                await StartAsync(settings, channelLost, stoppingToken);
                status.Started();
                LogConsuming(logger, topology.Consumer, topology.QueueCount);
                // Connection failures are recovered by the client (consumers included); a channel the broker closed
                // (e.g. a protocol error) is not, so that starts over here.
                await channelLost.Task.WaitAsync(stoppingToken);
                status.Stopped("channel closed");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                status.Stopped(ex.GetType().Name);
                LogConnectFailed(logger, topology.Consumer, ex.GetType().Name);
            }

            await CloseChannelsAsync();
            try
            {
                await Task.Delay(settings.ReconnectDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        await CloseChannelsAsync();
    }

    private async Task StartAsync(ConsumerOptions settings, TaskCompletionSource channelLost, CancellationToken cancellationToken)
    {
        var current = await connection.GetAsync(cancellationToken);
        _publishChannel = await current.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken);
        _consumeChannel = await current.CreateChannelAsync(cancellationToken: cancellationToken);
        await topology.DeclareAsync(_consumeChannel, cancellationToken);
        await _consumeChannel.BasicQosAsync(0, settings.Prefetch, global: false, cancellationToken);

        var consumeChannel = _consumeChannel;
        consumeChannel.ChannelShutdownAsync += (_, args) =>
        {
            // Closed by the broker while the connection stays up: no automatic recovery for this channel.
            if (args.Initiator == ShutdownInitiator.Peer && current.IsOpen)
            {
                channelLost.TrySetResult();
            }

            return Task.CompletedTask;
        };

        // A queue bound to several routing keys (booking.realtime-push, F-66) is listed once per binding but consumed once.
        foreach (var queue in topology.ConsumedQueues)
        {
            var consumer = new AsyncEventingBasicConsumer(consumeChannel);
            consumer.ReceivedAsync += (_, delivery) => OnReceivedAsync(consumeChannel, queue, delivery, cancellationToken);
            await consumeChannel.BasicConsumeAsync(queue.Name, autoAck: false, consumer, cancellationToken);
        }
    }

    private async Task OnReceivedAsync(IChannel channel, WorkQueueBinding queue, BasicDeliverEventArgs delivery, CancellationToken cancellationToken)
    {
        var properties = delivery.BasicProperties;
        // A header from the wire: never trust it to index the delay tiers.
        var retryCount = Math.Clamp(ReadInt(properties.Headers, MessageHeaders.RetryCount), 0, topology.DelayTiers.Count);
        var correlationId = properties.CorrelationId ?? ReadString(properties.Headers, MessageHeaders.CorrelationId);
        var message = new ReceivedMessage(queue.Name, delivery.RoutingKey, properties.MessageId, correlationId, retryCount, delivery.Body.ToArray());

        using var activity = StartActivity(queue, properties);
        using var scope = logger.BeginScope(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["correlation.id"] = correlationId,
            ["messaging.message.id"] = properties.MessageId,
            ["messaging.destination.name"] = queue.Name,
        });

        try
        {
            var failure = await HandleWithRetriesAsync(message, cancellationToken);
            if (failure is not null)
            {
                await RouteFailureAsync(queue, delivery, retryCount, failure, cancellationToken);
                activity?.SetStatus(ActivityStatusCode.Error, failure.Reason);
            }

            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Stopping, or the retry/dead-letter publish failed: give the message back to the broker unchanged.
            LogRequeued(logger, queue.Name, ex.GetType().Name);
            try
            {
                await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, CancellationToken.None);
            }
            catch (Exception nackFailure) when (nackFailure is not OutOfMemoryException)
            {
                // The channel is gone; the broker redelivers every unacked message anyway.
            }
        }
    }

    private async Task<Failure?> HandleWithRetriesAsync(ReceivedMessage message, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IMessageHandler>().HandleAsync(message, cancellationToken);
                return null;
            }
            catch (PermanentMessageException ex)
            {
                LogPermanentFailure(logger, message.Queue, ex.Reason);
                return new Failure(ex.Reason, ex.InnerException?.GetType().Name ?? ex.GetType().Name, Permanent: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                LogAttemptFailed(logger, message.Queue, attempt, ex.GetType().Name);
                if (attempt >= settings.InProcessAttempts)
                {
                    return new Failure("handler_failed", ex.GetType().Name, Permanent: false);
                }

                // Exponential backoff with full jitter inside the delivery (ADR 0006 retry policy).
                var cap = settings.InProcessBackoff * Math.Pow(2, attempt - 1);
                await Task.Delay(cap * Random.Shared.NextDouble(), cancellationToken);
            }
        }
    }

    private async Task RouteFailureAsync(WorkQueueBinding queue, BasicDeliverEventArgs delivery, int retryCount, Failure failure, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, object?>(delivery.BasicProperties.Headers ?? new Dictionary<string, object?>(), StringComparer.Ordinal);
        string exchange;
        if (!failure.Permanent && retryCount < topology.DelayTiers.Count)
        {
            exchange = topology.DelayExchange(topology.DelayTiers[retryCount]);
            headers[MessageHeaders.RetryCount] = retryCount + 1;
            LogDelayed(logger, queue.Name, exchange, retryCount + 1);
        }
        else
        {
            exchange = topology.DeadLetterExchange;
            var reason = failure.Permanent ? failure.Reason : "retries_exhausted";
            headers[MessageHeaders.FailureReason] = $"{reason}: {failure.ExceptionType}";
            LogDeadLettered(logger, queue.Name, reason, failure.ExceptionType);
        }

        var properties = new BasicProperties(delivery.BasicProperties) { Headers = headers, DeliveryMode = DeliveryModes.Persistent };
        // Routing key = the work queue's name: the requeue exchange routes an expired message back there.
        await _publishChannel!.BasicPublishAsync(exchange, queue.Name, mandatory: true, properties, delivery.Body, cancellationToken);
    }

    private static Activity? StartActivity(WorkQueueBinding queue, IReadOnlyBasicProperties properties)
    {
        var traceParent = ReadString(properties.Headers, MessageHeaders.TraceParent);
        var traceState = ReadString(properties.Headers, MessageHeaders.TraceState);
        ActivityContext.TryParse(traceParent, traceState, out var parent);
        var activity = ActivitySource.StartActivity("message.handle", ActivityKind.Consumer, parent);
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.destination.name", queue.Name);
        activity?.SetTag("messaging.message.id", properties.MessageId);
        return activity;
    }

    private static string? ReadString(IDictionary<string, object?>? headers, string name) =>
        headers is not null && headers.TryGetValue(name, out var value)
            ? value switch
            {
                byte[] bytes => Encoding.UTF8.GetString(bytes),
                string text => text,
                _ => null,
            }
            : null;

    private static int ReadInt(IDictionary<string, object?>? headers, string name) =>
        headers is not null && headers.TryGetValue(name, out var value)
            ? value switch
            {
                int number => number,
                long number => (int)Math.Clamp(number, int.MinValue, int.MaxValue),
                byte[] bytes when int.TryParse(Encoding.UTF8.GetString(bytes), out var parsed) => parsed,
                _ => 0,
            }
            : 0;

    private async Task CloseChannelsAsync()
    {
        foreach (var channel in new[] { _consumeChannel, _publishChannel })
        {
            if (channel is null)
            {
                continue;
            }

            try
            {
                await channel.DisposeAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A broken channel may fail to close; it is replaced on the next start.
            }
        }

        _consumeChannel = null;
        _publishChannel = null;
    }

    private sealed record Failure(string Reason, string ExceptionType, bool Permanent);

    [LoggerMessage(EventId = 5301, Level = LogLevel.Information, Message = "Consumer {Consumer} consuming {QueueCount} queues")]
    private static partial void LogConsuming(ILogger logger, string consumer, int queueCount);

    [LoggerMessage(EventId = 5302, Level = LogLevel.Warning, Message = "Consumer {Consumer} cannot reach the broker ({Error}); retrying")]
    private static partial void LogConnectFailed(ILogger logger, string consumer, string error);

    [LoggerMessage(EventId = 5303, Level = LogLevel.Warning, Message = "Message from {Queue} failed attempt {Attempt} ({Error})")]
    private static partial void LogAttemptFailed(ILogger logger, string queue, int attempt, string error);

    [LoggerMessage(EventId = 5304, Level = LogLevel.Warning, Message = "Message from {Queue} delayed via {Exchange} (retry {RetryCount})")]
    private static partial void LogDelayed(ILogger logger, string queue, string exchange, int retryCount);

    [LoggerMessage(EventId = 5305, Level = LogLevel.Error, Message = "Message from {Queue} dead-lettered: {Reason} ({Error})")]
    private static partial void LogDeadLettered(ILogger logger, string queue, string reason, string error);

    [LoggerMessage(EventId = 5306, Level = LogLevel.Warning, Message = "Message from {Queue} is permanently unprocessable: {Reason}")]
    private static partial void LogPermanentFailure(ILogger logger, string queue, string reason);

    [LoggerMessage(EventId = 5307, Level = LogLevel.Warning, Message = "Message from {Queue} returned to the queue ({Error})")]
    private static partial void LogRequeued(ILogger logger, string queue, string error);
}
