using System.Diagnostics;
using System.Text.Json;
using Booking.Application.Abstractions;
using Booking.Application.Security;
using Booking.Contracts;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using Booking.Domain.Rooms;
using Booking.Infrastructure.Auditing;
using Booking.Infrastructure.Persistence;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Infrastructure.Messaging;

/// <summary>The domain events of one aggregate in one save, in the order they were raised.</summary>
public sealed record PendingEvents(IHasDomainEvents Aggregate, IReadOnlyList<IDomainEvent> Events);

/// <summary>
/// F-52 (ADR 0006): adds one <see cref="OutboxMessage"/> per booking domain event to the save that commits the change,
/// next to its AuditLog row. Registered only when messaging is on (<c>RabbitMq:Host</c>), so without a broker nothing
/// accumulates. <c>streamVersion</c> is the booking's event count: the AuditLog rows already committed for it plus
/// the event's position in this save (every domain event has exactly one AuditLog row, ADR 0007).
/// </summary>
public sealed class OutboxWriter(ICurrentUser? currentUser, ICorrelationContext? correlation, TimeProvider time)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Enqueue(DbContext context, IReadOnlyList<PendingEvents> pending) =>
        EnqueueAsync(context, pending, sync: true, CancellationToken.None).AsTask().GetAwaiter().GetResult();

    public ValueTask EnqueueAsync(DbContext context, IReadOnlyList<PendingEvents> pending, CancellationToken cancellationToken) =>
        EnqueueAsync(context, pending, sync: false, cancellationToken);

    private async ValueTask EnqueueAsync(DbContext context, IReadOnlyList<PendingEvents> pending, bool sync, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(pending);
        var bookings = pending.Where(p => p.Aggregate is BookingEntity && p.Events.Count > 0).ToList();
        if (bookings.Count == 0)
        {
            return;
        }

        var events = bookings.SelectMany(p => p.Events).ToList();
        var roomIds = events.SelectMany(RoomIds).Distinct().ToList();
        var roomQuery = context.Set<Room>().AsNoTracking().Where(r => roomIds.Contains(r.Id));
        var rooms = (sync ? roomQuery.ToList() : await roomQuery.ToListAsync(cancellationToken)).ToDictionary(r => r.Id);

        // Prior events of the bookings that already exist (a new booking has none).
        var existing = bookings
            .Where(p => p.Events[0] is not BookingCreated)
            .Select(p => ((BookingEntity)p.Aggregate).Id.ToString())
            .ToList();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        if (existing.Count > 0)
        {
            var countQuery = context.Set<AuditLogEntry>().AsNoTracking()
                .Where(a => a.EntityType == AuditEntityTypes.Booking && existing.Contains(a.EntityId))
                .GroupBy(a => a.EntityId)
                .Select(g => new { EntityId = g.Key, Count = g.Count() });
            var rows = sync ? countQuery.ToList() : await countQuery.ToListAsync(cancellationToken);
            counts = rows.ToDictionary(r => r.EntityId, r => r.Count, StringComparer.Ordinal);
        }

        var correlationId = Bounded(correlation?.CorrelationId) ?? Bounded(Activity.Current?.TraceId.ToString());
        var role = currentUser?.Role?.ToString();
        var headers = TraceHeaders(correlationId);
        foreach (var (aggregate, raised) in bookings)
        {
            var booking = (BookingEntity)aggregate;
            var version = counts.GetValueOrDefault(booking.Id.ToString());
            foreach (var domainEvent in raised)
            {
                version++;
                var eventId = Guid.CreateVersion7(time.GetUtcNow());
                var (eventType, routingKey, data) = IntegrationEventMapper.Map(domainEvent, booking, rooms, role);
                var envelope = new EventEnvelope(
                    eventId,
                    eventType,
                    Version: 1,
                    OccurredAt(domainEvent).ToUniversalTime(),
                    correlationId ?? eventId.ToString("N"),
                    CausationId: null,
                    BookingEvents.Producer,
                    BookingEvents.StreamId(booking.Id),
                    version,
                    JsonSerializer.SerializeToElement(data, data.GetType(), Json));
                context.Add(new OutboxMessage
                {
                    EventId = eventId,
                    EventType = eventType,
                    RoutingKey = routingKey,
                    Payload = JsonSerializer.Serialize(envelope, Json),
                    Headers = JsonSerializer.Serialize(headers, Json),
                    OccurredAt = envelope.OccurredAt,
                    NextAttemptAt = envelope.OccurredAt,
                });
            }
        }
    }

    private static IEnumerable<int> RoomIds(IDomainEvent domainEvent) => domainEvent switch
    {
        BookingCreated created => [created.RoomId],
        BookingUpdated updated => [updated.Previous.RoomId, updated.Current.RoomId],
        BookingCancelled cancelled => [cancelled.RoomId],
        _ => [],
    };

    private static DateTimeOffset OccurredAt(IDomainEvent domainEvent) => domainEvent switch
    {
        BookingCreated created => created.OccurredAt,
        BookingUpdated updated => updated.OccurredAt,
        BookingCancelled cancelled => cancelled.OccurredAt,
        _ => throw new NotSupportedException($"No integration event for {domainEvent.GetType().Name}."),
    };

    /// <summary>
    /// The envelope allows 128 characters. The API already admits only <c>[A-Za-z0-9-]{1,64}</c> (F-42); checked again
    /// here so no other caller can put an unexpected value on the wire.
    /// </summary>
    private static string? Bounded(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Length > 128 || !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':')
            ? null
            : value;

    /// <summary>W3C trace context of the request, so the consumer's span joins the producer's trace (ADR 0012).</summary>
    private static Dictionary<string, string> TraceHeaders(string? correlationId)
    {
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (correlationId is not null)
        {
            headers[MessageHeaders.CorrelationId] = correlationId;
        }

        if (Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity)
        {
            headers[MessageHeaders.TraceParent] = activity.Id!;
            // Untrusted inbound value: kept only within the W3C limit (security review F-52).
            if (activity.TraceStateString is { Length: > 0 and <= 512 })
            {
                headers[MessageHeaders.TraceState] = activity.TraceStateString;
            }
        }

        return headers;
    }
}

/// <summary>
/// Booking domain event -> integration event v1 (<c>docs/architecture/events</c>). The aggregate supplies what the
/// domain event does not carry: the hotel and, on cancellation, the unchanged total.
/// </summary>
public static class IntegrationEventMapper
{
    /// <summary>Static rate until the Pricing service (F-53) publishes quotes.</summary>
    public const string PriceSource = "Static";

    public const string Currency = "USD";

    public static (string EventType, string RoutingKey, object Data) Map(
        IDomainEvent domainEvent, BookingEntity booking, IReadOnlyDictionary<int, Room> rooms, string? role)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        ArgumentNullException.ThrowIfNull(booking);
        var hotelId = booking.HotelId;
        ArgumentNullException.ThrowIfNull(rooms);
        return domainEvent switch
        {
            BookingCreated e => (BookingEvents.Created, BookingEvents.CreatedRoutingKey, new BookingCreatedV1(
                e.BookingId, hotelId, e.GuestId, e.RoomId, rooms[e.RoomId].RoomNumber, rooms[e.RoomId].RoomType.ToString(),
                e.CheckIn, e.CheckOut, Nights(e.CheckIn, e.CheckOut), BookingStatus.Confirmed.ToString(), e.TotalAmount,
                Currency, PriceSource, role)),
            BookingUpdated e => (BookingEvents.DatesChanged, BookingEvents.DatesChangedRoutingKey, new BookingDatesChangedV1(
                e.BookingId, hotelId, e.GuestId, Stay(e.Current, rooms), Stay(e.Previous, rooms), Currency, PriceSource, role)),
            BookingCancelled e => (BookingEvents.Cancelled, BookingEvents.CancelledRoutingKey, new BookingCancelledV1(
                e.BookingId, hotelId, e.GuestId, e.RoomId, rooms[e.RoomId].RoomType.ToString(), e.CheckIn, e.CheckOut,
                Nights(e.CheckIn, e.CheckOut), booking.TotalAmount, Currency, e.OccurredAt.ToUniversalTime(), role)),
            _ => throw new NotSupportedException($"No integration event for {domainEvent.GetType().Name}."),
        };
    }

    private static BookingStayV1 Stay(BookingStay stay, IReadOnlyDictionary<int, Room> rooms) => new(
        stay.RoomId, rooms[stay.RoomId].RoomNumber, rooms[stay.RoomId].RoomType.ToString(), stay.CheckIn, stay.CheckOut,
        Nights(stay.CheckIn, stay.CheckOut), stay.TotalAmount);

    private static int Nights(DateOnly checkIn, DateOnly checkOut) => checkOut.DayNumber - checkIn.DayNumber;
}
