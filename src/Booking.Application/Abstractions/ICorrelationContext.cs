namespace Booking.Application.Abstractions;

/// <summary>
/// The human-facing correlation id of the current operation (<c>X-Correlation-ID</c>, F-42, ADR 0012 section 2).
/// Stored on audit rows and carried by every log line of the request.
/// </summary>
public interface ICorrelationContext
{
    /// <summary>The id, or <c>null</c> outside a request (tools, tests).</summary>
    string? CorrelationId { get; }
}
