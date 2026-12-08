using RabbitMQ.Client;

namespace BuildingBlocks.Messaging;

/// <summary>A work queue of a consumer service: <c>{consumer}.{event-kebab}.v{major}</c>, bound to a producer exchange.</summary>
public sealed record WorkQueueBinding(string Name, string Exchange, string RoutingKey);

/// <summary>A retry delay tier: <c>{consumer}.delay.{Name}</c> holds a message for <see cref="Ttl"/>, then returns it.</summary>
public sealed record DelayTier(string Name, TimeSpan Ttl);

/// <summary>
/// The broker objects one consumer service owns (ADR 0006 "Wire format and topology", <c>docs/api/asyncapi.yaml</c>):
/// quorum work queues bound to the producer exchanges, fanout delay exchanges with a TTL queue each that dead-letter
/// back through the <c>{consumer}.requeue</c> direct exchange, and the <c>{consumer}.dlx</c> fanout exchange in front
/// of the <c>{consumer}.dead-letter</c> queue. Declared idempotently at start-up by the service itself; its broker
/// user may configure only <c>{consumer}.*</c> and read the producer exchanges (T-38).
/// </summary>
public sealed class ConsumerTopology
{
    /// <summary>Quorum queues dead-letter a message the broker delivered this many times (poison message, T-40).</summary>
    public const int DeliveryLimit = 5;

    /// <summary>The dead-letter queue keeps messages 7 days (T-40).</summary>
    public static readonly TimeSpan DeadLetterTtl = TimeSpan.FromDays(7);

    /// <summary>ADR 0006: 10 s, 1 min, 5 min.</summary>
    public static readonly IReadOnlyList<DelayTier> DefaultDelayTiers =
    [
        new("10s", TimeSpan.FromSeconds(10)),
        new("1m", TimeSpan.FromMinutes(1)),
        new("5m", TimeSpan.FromMinutes(5)),
    ];

    public ConsumerTopology(string consumer, IReadOnlyList<WorkQueueBinding> queues, IReadOnlyList<DelayTier>? delayTiers = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consumer);
        ArgumentNullException.ThrowIfNull(queues);
        if (queues.Count == 0 || queues.Any(queue => !queue.Name.StartsWith(consumer + ".", StringComparison.Ordinal)))
        {
            throw new ArgumentException($"A consumer owns only queues named '{consumer}.*'.", nameof(queues));
        }

        Consumer = consumer;
        Queues = queues;
        ConsumedQueues = [.. queues.DistinctBy(queue => queue.Name, StringComparer.Ordinal)];
        DelayTiers = delayTiers ?? DefaultDelayTiers;
    }

    public string Consumer { get; }

    /// <summary>One entry per binding; a queue bound to several routing keys appears once per key.</summary>
    public IReadOnlyList<WorkQueueBinding> Queues { get; }

    /// <summary>Each queue once, as the host consumes them (F-66: <c>booking.realtime-push</c> has three bindings).</summary>
    public IReadOnlyList<WorkQueueBinding> ConsumedQueues { get; }

    public int QueueCount => ConsumedQueues.Count;

    public IReadOnlyList<DelayTier> DelayTiers { get; }

    public string RequeueExchange => $"{Consumer}.requeue";

    public string DeadLetterExchange => $"{Consumer}.dlx";

    public string DeadLetterQueue => $"{Consumer}.dead-letter";

    public string DelayExchange(DelayTier tier)
    {
        ArgumentNullException.ThrowIfNull(tier);
        return $"{Consumer}.delay.{tier.Name}";
    }

    /// <summary>Arguments of every work queue, as <c>asyncapi.yaml</c> lists them (<c>x-queue-arguments</c>).</summary>
    public IDictionary<string, object?> WorkQueueArguments() => new Dictionary<string, object?>(StringComparer.Ordinal)
    {
        ["x-queue-type"] = "quorum",
        ["x-dead-letter-exchange"] = DeadLetterExchange,
        ["x-delivery-limit"] = DeliveryLimit,
    };

    public async Task DeclareAsync(IChannel channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        await channel.ExchangeDeclareAsync(DeadLetterExchange, ExchangeType.Fanout, durable: true, autoDelete: false, cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(DeadLetterQueue, durable: true, exclusive: false, autoDelete: false,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["x-queue-type"] = "quorum",
                ["x-message-ttl"] = (long)DeadLetterTtl.TotalMilliseconds,
            },
            cancellationToken: cancellationToken);
        await channel.QueueBindAsync(DeadLetterQueue, DeadLetterExchange, string.Empty, cancellationToken: cancellationToken);

        await channel.ExchangeDeclareAsync(RequeueExchange, ExchangeType.Direct, durable: true, autoDelete: false, cancellationToken: cancellationToken);
        foreach (var tier in DelayTiers)
        {
            var name = DelayExchange(tier);
            await channel.ExchangeDeclareAsync(name, ExchangeType.Fanout, durable: true, autoDelete: false, cancellationToken: cancellationToken);
            // No x-dead-letter-routing-key: an expired message keeps the routing key it was delayed with, which is
            // the name of its work queue, and the requeue exchange routes it back there by that name.
            await channel.QueueDeclareAsync(name, durable: true, exclusive: false, autoDelete: false,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["x-message-ttl"] = (long)tier.Ttl.TotalMilliseconds,
                    ["x-dead-letter-exchange"] = RequeueExchange,
                },
                cancellationToken: cancellationToken);
            await channel.QueueBindAsync(name, name, string.Empty, cancellationToken: cancellationToken);
        }

        foreach (var queue in ConsumedQueues)
        {
            await channel.QueueDeclareAsync(queue.Name, durable: true, exclusive: false, autoDelete: false, WorkQueueArguments(), cancellationToken: cancellationToken);
            await channel.QueueBindAsync(queue.Name, RequeueExchange, queue.Name, cancellationToken: cancellationToken);
        }

        foreach (var queue in Queues)
        {
            await channel.QueueBindAsync(queue.Name, queue.Exchange, queue.RoutingKey, cancellationToken: cancellationToken);
        }
    }
}
