using System.Diagnostics;
using System.Text;
using RabbitMQ.Client;

namespace BuildingBlocks.Messaging;

/// <summary>A message ready for the wire: the envelope JSON plus its AMQP properties and headers.</summary>
public sealed record OutgoingMessage(
    Guid EventId,
    string EventType,
    int EventVersion,
    string RoutingKey,
    string Body,
    string CorrelationId,
    IReadOnlyDictionary<string, string> Headers);

/// <summary>
/// Publishes with publisher confirms and the <c>mandatory</c> flag (ADR 0006): the call returns only after the broker
/// acked the message, and throws when it nacked, returned it as unroutable, or the connection failed.
/// One channel per publisher; callers publish one message at a time. The exchange must exist (broker definitions).
/// </summary>
public sealed class RabbitMqPublisher(RabbitMqConnection connection) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HashSet<string> _declared = new(StringComparer.Ordinal);
    private IChannel? _channel;

    /// <summary>Checks that the exchange exists; it is part of the broker's definitions, not created by the producer.</summary>
    public async Task EnsureExchangeAsync(string exchange, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var channel = await ChannelAsync(cancellationToken);
            await DeclareAsync(channel, exchange, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task PublishAsync(string exchange, OutgoingMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        // F-64 (ADR 0006/0012): the relay runs outside the request, so the span continues the trace captured in the
        // outbox row; RabbitMQ.Client's own publish span is its child and writes a traceparent of the same trace.
        using var activity = StartPublishActivity(exchange, message);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var channel = await ChannelAsync(cancellationToken);
            await DeclareAsync(channel, exchange, cancellationToken);
            var headers = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [MessageHeaders.CorrelationId] = message.CorrelationId,
                [MessageHeaders.EventVersion] = message.EventVersion,
            };
            foreach (var (name, value) in message.Headers)
            {
                headers[name] = value;
            }

            var properties = new BasicProperties
            {
                MessageId = message.EventId.ToString(),
                Type = message.EventType,
                CorrelationId = message.CorrelationId,
                ContentType = "application/json",
                DeliveryMode = DeliveryModes.Persistent,
                Headers = headers,
            };
            try
            {
                await channel.BasicPublishAsync(exchange, message.RoutingKey, mandatory: true, properties, Encoding.UTF8.GetBytes(message.Body), cancellationToken);
            }
            catch (Exception ex)
            {
                activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
                // A failed channel is replaced on the next call.
                await ResetAsync();
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await ResetAsync();
        _gate.Dispose();
    }

    private async Task<IChannel> ChannelAsync(CancellationToken cancellationToken)
    {
        if (_channel is { IsOpen: true } open)
        {
            return open;
        }

        await ResetAsync();
        var current = await connection.GetAsync(cancellationToken);
        _channel = await current.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken);
        return _channel;
    }

    private async Task DeclareAsync(IChannel channel, string exchange, CancellationToken cancellationToken)
    {
        if (_declared.Contains(exchange))
        {
            return;
        }

        // Passive: the producer's broker user has no configure right, so it can neither create nor delete the
        // exchange and its consumers' bindings (T-38). A missing exchange fails the publish; the row stays pending.
        await channel.ExchangeDeclarePassiveAsync(exchange, cancellationToken);
        _declared.Add(exchange);
    }

    private async Task ResetAsync()
    {
        _declared.Clear();
        if (_channel is not null)
        {
            try
            {
                await _channel.DisposeAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Closing a broken channel can fail; the next call opens a new one.
            }

            _channel = null;
        }
    }

    private static Activity? StartPublishActivity(string exchange, OutgoingMessage message)
    {
        ActivityContext parent = default;
        if (message.Headers.TryGetValue(MessageHeaders.TraceParent, out var traceParent))
        {
            message.Headers.TryGetValue(MessageHeaders.TraceState, out var traceState);
            ActivityContext.TryParse(traceParent, traceState, isRemote: true, out parent);
        }

        var activity = RabbitMqConsumerHost.ActivitySource.StartActivity("outbox.publish", ActivityKind.Producer, parent);
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.destination.name", exchange);
        activity?.SetTag("messaging.rabbitmq.destination.routing_key", message.RoutingKey);
        activity?.SetTag("messaging.message.id", message.EventId.ToString());
        return activity;
    }
}
