using System.Text.Json;
using System.Text.Json.Serialization;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using Booking.Domain.Guests;

namespace Booking.Infrastructure.EventStore;

/// <summary>
/// One row of the append-only event store <c>BookingEvents</c> (F-54, ADR 0007 option A): the booking's domain events,
/// written in the same transaction as the <c>Bookings</c> row they changed. <c>booking_app</c> may only INSERT and
/// SELECT, and a trigger rejects UPDATE, DELETE and TRUNCATE for every role (T-32).
/// </summary>
public sealed class StoredEvent
{
    /// <summary>Total order of all events (identity), for replay and catch-up feeds.</summary>
    public long GlobalPosition { get; set; }

    /// <summary><c>booking-{id}</c>, the same stream id as the integration events (ADR 0006).</summary>
    public required string StreamId { get; set; }

    /// <summary>Position in the stream; unique per stream (optimistic concurrency) and the integration <c>streamVersion</c>.</summary>
    public int StreamVersion { get; set; }

    /// <summary>UUIDv7; also the integration event's <c>eventId</c> and <c>AuditLog.EventId</c>.</summary>
    public Guid EventId { get; set; }

    /// <summary>One of <see cref="StoredEventTypes"/>.</summary>
    public required string EventType { get; set; }

    /// <summary>Schema version of <see cref="Data"/> (upcasters on read when it changes).</summary>
    public int EventVersion { get; set; } = 1;

    /// <summary>The domain event as JSON: ids, dates and amounts only, no personal data (ADR 0015).</summary>
    public required string Data { get; set; }

    /// <summary><c>userId</c>, <c>role</c>, <c>correlationId</c>, <c>traceId</c> of the command that raised it.</summary>
    public required string Metadata { get; set; }

    /// <summary>UTC instant (D-09).</summary>
    public DateTimeOffset OccurredAt { get; set; }
}

/// <summary>Values of <see cref="StoredEvent.EventType"/>; the names of ADR 0007's table.</summary>
public static class StoredEventTypes
{
    public const string BookingCreated = nameof(BookingCreated);
    public const string BookingDatesChanged = nameof(BookingDatesChanged);
    public const string BookingCancelled = nameof(BookingCancelled);

    /// <summary>Baseline written by the F-54 migration for each booking that existed before the event store.</summary>
    public const string BookingImported = nameof(BookingImported);

    /// <summary>F-62: stream <c>guest-{id}</c>, ids, time and role only (ADR 0015).</summary>
    public const string GuestErased = nameof(GuestErased);
}

/// <summary>
/// The full state of a booking that existed before F-54, as the migration's baseline event. Its stream version is the
/// number of events already published for the booking (its AuditLog rows), so consumers that order by stream version
/// (pricing-api) keep accepting the events that follow (see the migration's notes).
/// </summary>
public sealed record BookingImported(
    Guid BookingId,
    Guid GuestId,
    int RoomId,
    int HotelId,
    DateOnly CheckIn,
    DateOnly CheckOut,
    BookingStatus Status,
    decimal TotalAmount,
    PriceSource PriceSource,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>(De)serialises the stored payloads. Enums as names, so the JSON reads like the integration events.</summary>
public static class StoredEventSerializer
{
    public const int CurrentVersion = 1;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    public static (string EventType, string Data) Serialize(IDomainEvent domainEvent) => domainEvent switch
    {
        BookingCreated created => (StoredEventTypes.BookingCreated, JsonSerializer.Serialize(created, Json)),
        BookingUpdated updated => (StoredEventTypes.BookingDatesChanged, JsonSerializer.Serialize(updated, Json)),
        BookingCancelled cancelled => (StoredEventTypes.BookingCancelled, JsonSerializer.Serialize(cancelled, Json)),
        GuestErased erased => (StoredEventTypes.GuestErased, JsonSerializer.Serialize(erased, Json)),
        _ => throw new NotSupportedException($"No stored event type for {domainEvent.GetType().Name}."),
    };

    /// <summary>The payload as its record type; an unknown type or version fails loudly instead of being skipped.</summary>
    public static object Deserialize(StoredEvent stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (stored.EventVersion != CurrentVersion)
        {
            throw new NotSupportedException($"{stored.EventType} v{stored.EventVersion} has no upcaster.");
        }

        return stored.EventType switch
        {
            StoredEventTypes.BookingCreated => Read<BookingCreated>(stored),
            StoredEventTypes.BookingDatesChanged => Read<BookingUpdated>(stored),
            StoredEventTypes.BookingCancelled => Read<BookingCancelled>(stored),
            StoredEventTypes.BookingImported => Read<BookingImported>(stored),
            StoredEventTypes.GuestErased => Read<GuestErased>(stored),
            _ => throw new NotSupportedException($"Unknown stored event type {stored.EventType}."),
        };
    }

    private static T Read<T>(StoredEvent stored) =>
        JsonSerializer.Deserialize<T>(stored.Data, Json) ?? throw new InvalidOperationException($"Empty {stored.EventType} payload.");
}
