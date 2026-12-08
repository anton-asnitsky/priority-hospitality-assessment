namespace Loyalty.Api.Infrastructure.Messaging;

/// <summary>
/// F-71 (ADR 0006, as booking-api F-52): one integration event waiting for, or done with, the relay to RabbitMQ. Written in the same
/// transaction as the ledger change it describes, so an event exists exactly when its change committed.
/// <see cref="Payload"/> is the whole envelope v1 JSON (ids, tiers and a balance only: no personal data, T-39).
/// </summary>
public sealed class OutboxMessage
{
    public long Id { get; set; }

    /// <summary>Envelope <c>eventId</c> (UUIDv7) and AMQP <c>message-id</c>: the consumers' idempotency key.</summary>
    public Guid EventId { get; set; }

    public required string EventType { get; set; }

    public required string RoutingKey { get; set; }

    /// <summary>The envelope JSON, published byte for byte.</summary>
    public required string Payload { get; set; }

    /// <summary>AMQP headers as a JSON object of strings (correlation id, trace context).</summary>
    public required string Headers { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Claims so far; the relay's backoff grows with it.</summary>
    public int AttemptCount { get; set; }

    /// <summary>Not claimable before this instant: now for a new row, a lease or a backoff after a claim.</summary>
    public DateTimeOffset NextAttemptAt { get; set; }

    /// <summary>Set when the broker confirmed the message; such rows are deleted after the retention period.</summary>
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>The last failure, an exception type and message without payload data.</summary>
    public string? LastError { get; set; }
}
