using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Booking.Application.Abstractions;
using Booking.Application.Security;
using Booking.Contracts;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using Booking.Domain.Guests;
using Booking.Infrastructure.EventStore;
using Booking.Infrastructure.Messaging;
using Booking.Infrastructure.Persistence;
using Booking.Infrastructure.ReadModels;
using Booking.Infrastructure.Realtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Infrastructure.Auditing;

/// <summary>
/// F-18 / F-54 (R-14, B-21, ADR 0007): inside the same <c>SaveChanges</c> as the change, appends each domain event of
/// the tracked bookings to the event store (<see cref="StoredEvent"/>, next stream version) and projects it into its
/// <see cref="AuditLogEntry"/> (linked by <c>EventId</c>), so the change, its events and its audit rows commit or roll
/// back together. Events are cleared once recorded: the rows stay Added, so a retried save (deadlock retry) writes
/// them once. F-52: with messaging on, the same events become outbox rows with the same event id and stream version.
/// F-66: with messaging off, the committed changes are pushed in-process once the save has succeeded (with messaging on
/// booking-api pushes them from its own <c>booking.realtime-push</c> queue instead, so this notifier is not given).
/// </summary>
public sealed class AuditInterceptor(
    ICurrentUser? currentUser,
    ICorrelationContext? correlation = null,
    OutboxWriter? outbox = null,
    IBookingChangeNotifier? notifier = null) : SaveChangesInterceptor, IDbTransactionInterceptor
{
    /// <summary>Recorded but not yet committed; kept across a retried save, pushed after the one that succeeds.</summary>
    private readonly List<BookingChange> _unpushed = [];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context)
        {
            var pending = RecordAsync(context, sync: true, CancellationToken.None).AsTask().GetAwaiter().GetResult();
            outbox?.Enqueue(context, pending);
            Remember(pending);
        }

        return base.SavingChanges(eventData, result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context?.Database.CurrentTransaction is null)
        {
            PushAsync(CancellationToken.None).GetAwaiter().GetResult();
        }

        return base.SavedChanges(eventData, result);
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        // Inside an explicit transaction (BookingStore: room advisory locks) the change is not committed yet: the push
        // waits for TransactionCommitted, so a client never re-reads, or hears about, an uncommitted change.
        if (eventData.Context?.Database.CurrentTransaction is null)
        {
            // Committed: the request's token no longer matters to a best-effort push.
            await PushAsync(CancellationToken.None);
        }

        return await base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public void TransactionCommitted(System.Data.Common.DbTransaction transaction, TransactionEndEventData eventData) =>
        PushAsync(CancellationToken.None).GetAwaiter().GetResult();

    public Task TransactionCommittedAsync(System.Data.Common.DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) =>
        PushAsync(CancellationToken.None);

    // A rolled-back attempt keeps its changes: the store retries the save (deadlock), and the events were recorded
    // once, so they are pushed after the attempt that commits. If none does, they go with the request's scope.

    private void Remember(List<PendingEvents> pending)
    {
        if (notifier is not null)
        {
            _unpushed.AddRange(BookingChanges.From(pending));
        }
    }

    private async Task PushAsync(CancellationToken cancellationToken)
    {
        if (notifier is null || _unpushed.Count == 0)
        {
            return;
        }

        BookingChange[] changes = [.. _unpushed];
        _unpushed.Clear();
        await notifier.NotifyAsync(changes, cancellationToken);
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context)
        {
            var pending = await RecordAsync(context, sync: false, cancellationToken);
            if (outbox is not null)
            {
                // F-52: the integration events join the same transaction as the change and its audit rows (ADR 0006).
                await outbox.EnqueueAsync(context, pending, cancellationToken);
            }

            Remember(pending);
        }

        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private async ValueTask<List<PendingEvents>> RecordAsync(DbContext context, bool sync, CancellationToken cancellationToken)
    {
        var aggregates = context.ChangeTracker.Entries<IHasDomainEvents>()
            .Select(entry => entry.Entity)
            .Where(aggregate => aggregate.DomainEvents.Count > 0)
            .Select(aggregate => aggregate is BookingEntity or Guest
                ? aggregate
                : throw new NotSupportedException($"No event stream for {aggregate.GetType().Name}."))
            .ToList();
        if (aggregates.Count == 0)
        {
            return [];
        }

        var bookings = aggregates.OfType<BookingEntity>().ToList();
        // F-55: the read models follow the same change in the same transaction (ADR 0007 inline projections).
        // Guest events (F-62) change no read model: the history rows hold ids, never personal data.
        if (bookings.Count > 0)
        {
            await ReadModelProjector.ProjectAsync(context, bookings, sync, cancellationToken);
        }

        var versions = await CurrentVersionsAsync(context, aggregates, sync, cancellationToken);
        var userId = currentUser?.UserId?.ToString();
        var role = currentUser?.Role?.ToString();
        // The request's X-Correlation-ID (F-42); the trace id outside a request (tools, tests).
        var traceId = Activity.Current?.TraceId.ToString();
        var correlationId = CorrelationIds.Bounded(correlation?.CorrelationId) ?? traceId;
        var metadata = JsonSerializer.Serialize(new { userId, role, correlationId, traceId }, StoredEventSerializer.Json);
        var pending = new List<PendingEvents>(aggregates.Count);
        foreach (var aggregate in aggregates)
        {
            var streamId = StreamIdOf(aggregate);
            var version = versions.GetValueOrDefault(streamId);
            var recorded = new List<RecordedEvent>(aggregate.DomainEvents.Count);
            foreach (var domainEvent in aggregate.DomainEvents)
            {
                version++;
                var occurredAt = DomainEventTimes.OccurredAt(domainEvent).ToUniversalTime();
                var eventId = Guid.CreateVersion7(occurredAt);
                var (eventType, data) = StoredEventSerializer.Serialize(domainEvent);
                context.Add(new StoredEvent
                {
                    StreamId = streamId,
                    StreamVersion = version,
                    EventId = eventId,
                    EventType = eventType,
                    EventVersion = StoredEventSerializer.CurrentVersion,
                    Data = data,
                    Metadata = metadata,
                    OccurredAt = occurredAt,
                });
                var entry = AuditProjection.ToEntry(domainEvent, userId, correlationId);
                entry.EventId = eventId;
                context.Add(entry);
                recorded.Add(new RecordedEvent(domainEvent, eventId, version));
            }

            pending.Add(new PendingEvents(aggregate, recorded));
            aggregate.ClearDomainEvents();
        }

        return pending;
    }

    private static string StreamIdOf(IHasDomainEvents aggregate) => aggregate switch
    {
        BookingEntity booking => BookingEvents.StreamId(booking.Id),
        Guest guest => GuestEvents.StreamId(guest.Id),
        _ => throw new NotSupportedException($"No event stream for {aggregate.GetType().Name}."),
    };

    /// <summary>
    /// The last stream version of each existing booking (a new booking, whose first event is <c>BookingCreated</c>,
    /// has none). Two concurrent writers of one booking would pick the same next version; the unique
    /// (<c>StreamId</c>, <c>StreamVersion</c>) index and the booking's own row version reject the second.
    /// </summary>
    private static async ValueTask<Dictionary<string, int>> CurrentVersionsAsync(
        DbContext context, List<IHasDomainEvents> aggregates, bool sync, CancellationToken cancellationToken)
    {
        var existing = aggregates
            .Where(a => a.DomainEvents[0] is not BookingCreated)
            .Select(StreamIdOf)
            .ToList();
        if (existing.Count == 0)
        {
            return new Dictionary<string, int>(StringComparer.Ordinal);
        }

        var query = context.Set<StoredEvent>().AsNoTracking()
            .Where(e => existing.Contains(e.StreamId))
            .GroupBy(e => e.StreamId)
            .Select(g => new { StreamId = g.Key, Version = g.Max(e => e.StreamVersion) });
        var rows = sync ? query.ToList() : await query.ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.StreamId, r => r.Version, StringComparer.Ordinal);
    }
}

/// <summary>When a booking domain event happened.</summary>
public static class DomainEventTimes
{
    public static DateTimeOffset OccurredAt(IDomainEvent domainEvent) => domainEvent switch
    {
        BookingCreated created => created.OccurredAt,
        BookingUpdated updated => updated.OccurredAt,
        BookingCancelled cancelled => cancelled.OccurredAt,
        GuestErased erased => erased.OccurredAt,
        _ => throw new NotSupportedException($"No time for {domainEvent?.GetType().Name}."),
    };
}

/// <summary>Domain event -> AuditLog row, the table in ADR 0007 ("AuditLog as a projection").</summary>
public static class AuditProjection
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly string[] ErasedFields = ["firstName", "lastName", "email", "phone"];

    public static AuditLogEntry ToEntry(IDomainEvent domainEvent, string? userId, string? correlationId)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        return domainEvent switch
        {
            BookingCreated created => new AuditLogEntry
            {
                Action = AuditActions.Created,
                EntityType = AuditEntityTypes.Booking,
                EntityId = created.BookingId.ToString(),
                UserId = userId,
                Timestamp = created.OccurredAt,
                // Ids, dates and amounts only - no personal data (ADR 0015).
                Changes = JsonSerializer.Serialize(
                    new
                    {
                        created.GuestId,
                        created.RoomId,
                        CheckIn = created.CheckIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        CheckOut = created.CheckOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        created.TotalAmount,
                    },
                    Json),
                CorrelationId = correlationId,
            },
            BookingUpdated updated => new AuditLogEntry
            {
                Action = AuditActions.Updated,
                EntityType = AuditEntityTypes.Booking,
                EntityId = updated.BookingId.ToString(),
                UserId = userId,
                Timestamp = updated.OccurredAt,
                Changes = JsonSerializer.Serialize(ChangedFields(updated.Previous, updated.Current), Json),
                CorrelationId = correlationId,
            },
            BookingCancelled cancelled => new AuditLogEntry
            {
                Action = AuditActions.Cancelled,
                EntityType = AuditEntityTypes.Booking,
                EntityId = cancelled.BookingId.ToString(),
                UserId = userId,
                Timestamp = cancelled.OccurredAt,
                Changes = JsonSerializer.Serialize(new { status = new { from = "Confirmed", to = "Cancelled" } }, Json),
                CorrelationId = correlationId,
            },
            GuestErased erased => new AuditLogEntry
            {
                Action = AuditActions.Erased,
                EntityType = AuditEntityTypes.Guest,
                EntityId = erased.GuestId.ToString(),
                UserId = userId,
                Timestamp = erased.OccurredAt,
                // ADR 0015 rule 3: the names of the anonymised fields, never their values.
                Changes = JsonSerializer.Serialize(new { anonymised = ErasedFields, erased.RequestedByRole }, Json),
                CorrelationId = correlationId,
            },
            _ => throw new NotSupportedException($"No audit projection for {domainEvent.GetType().Name}."),
        };
    }

    /// <summary>Only the fields that changed, each as <c>{ "from": ..., "to": ... }</c> (R-14 "changes").</summary>
    private static Dictionary<string, object> ChangedFields(BookingStay previous, BookingStay current)
    {
        var changes = new Dictionary<string, object>(StringComparer.Ordinal);
        Add(changes, "roomId", previous.RoomId, current.RoomId);
        Add(changes, "checkIn", Date(previous.CheckIn), Date(current.CheckIn));
        Add(changes, "checkOut", Date(previous.CheckOut), Date(current.CheckOut));
        Add(changes, "totalAmount", previous.TotalAmount, current.TotalAmount);
        return changes;

        static void Add<T>(Dictionary<string, object> changes, string field, T from, T to)
        {
            if (!EqualityComparer<T>.Default.Equals(from, to))
            {
                changes[field] = new { from, to };
            }
        }
    }

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>Values of <c>AuditLog.Action</c> (R-14).</summary>
public static class AuditActions
{
    public const string Created = nameof(Created);
    public const string Updated = nameof(Updated);
    public const string Cancelled = nameof(Cancelled);

    /// <summary>F-62: a guest's personal data was anonymised (GDPR Art. 17).</summary>
    public const string Erased = nameof(Erased);
}

/// <summary>Values of <c>AuditLog.EntityType</c>.</summary>
public static class AuditEntityTypes
{
    public const string Booking = nameof(Booking);
    public const string Guest = nameof(Guest);
}
