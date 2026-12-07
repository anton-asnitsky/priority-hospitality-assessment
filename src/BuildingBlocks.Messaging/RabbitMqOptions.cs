namespace BuildingBlocks.Messaging;

/// <summary>
/// <c>RabbitMq:*</c>. Messaging is on only when <see cref="Host"/> is set (deployment view P3): empty means no
/// broker, nothing is enqueued or relayed, and the mandatory scope runs without RabbitMQ.
/// </summary>
public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string? Host { get; set; }

    public int Port { get; set; } = 5672;

    /// <summary>One vhost for the platform (deployment view 4.3).</summary>
    public string VirtualHost { get; set; } = "/hotel";

    /// <summary>One least-privilege broker user per service (threat model T-38).</summary>
    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public bool Enabled => !string.IsNullOrWhiteSpace(Host);
}

/// <summary>AMQP header names of the wire format (<c>docs/api/asyncapi.yaml</c> AmqpHeaders).</summary>
public static class MessageHeaders
{
    public const string CorrelationId = "X-Correlation-ID";
    public const string EventVersion = "x-event-version";
    public const string TraceParent = "traceparent";
    public const string TraceState = "tracestate";
    public const string RetryCount = "x-retry-count";
    public const string FailureReason = "x-failure-reason";
}
