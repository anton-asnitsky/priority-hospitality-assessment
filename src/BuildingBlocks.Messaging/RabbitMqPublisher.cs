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
/// One channel per publisher; callers publish one message at a time.
/// </summary>
public sealed class RabbitMqPublisher(RabbitMqConnection connection) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HashSet<string> _declared = new(StringComparer.Ordinal);
    private IChannel? _channel;

    /// <summary>Declares the producer's durable topic exchange (idempotent; the broker user may configure only its own).</summary>
    public async Task DeclareExchangeAsync(string exchange, CancellationToken cancellationToken)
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
            catch
            {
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

        await channel.ExchangeDeclareAsync(exchange, ExchangeType.Topic, durable: true, autoDelete: false, cancellationToken: cancellationToken);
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
}
