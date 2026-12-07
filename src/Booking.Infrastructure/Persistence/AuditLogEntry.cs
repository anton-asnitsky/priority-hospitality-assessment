namespace Booking.Infrastructure.Persistence;

/// <summary>
/// One append-only audit record (R-14). Written by the SaveChanges interceptor (F-18);
/// <c>booking_app</c> may only INSERT and SELECT, and a trigger rejects UPDATE / DELETE (T-32).
/// </summary>
public sealed class AuditLogEntry
{
    public long Id { get; set; }

    /// <summary><c>Created</c>, <c>Updated</c> or <c>Cancelled</c>.</summary>
    public required string Action { get; set; }

    public required string EntityType { get; set; }

    /// <summary>UUID or integer id as text.</summary>
    public required string EntityId { get; set; }

    /// <summary>The acting user (<c>sub</c> claim); null for system actions.</summary>
    public string? UserId { get; set; }

    /// <summary>UTC instant (D-09).</summary>
    public DateTimeOffset Timestamp { get; set; }

    /// <summary>Changed properties as JSON (no personal data, ADR 0015).</summary>
    public string? Changes { get; set; }

    public string? CorrelationId { get; set; }

    /// <summary>
    /// F-54: the <c>BookingEvents</c> row this entry projects (unique, so the projection is idempotent); null for rows
    /// written before the event store existed (ADR 0007: legacy rows are not rewritten).
    /// </summary>
    public Guid? EventId { get; set; }
}
