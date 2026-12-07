using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Booking.Application.Abstractions;
using Booking.Application.Security;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using Booking.Infrastructure.Messaging;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Booking.Infrastructure.Auditing;

/// <summary>
/// F-18 (R-14, ADR 0007): turns the domain events of tracked aggregates into <see cref="AuditLogEntry"/> rows
/// inside the same <c>SaveChanges</c>, so the change and its audit row commit or roll back together.
/// Events are cleared once projected: the rows stay Added, so a retried save (deadlock retry) writes them once.
/// F-52: with messaging on, the same events become outbox rows in the same save (<see cref="OutboxWriter"/>).
/// </summary>
public sealed class AuditInterceptor(
    ICurrentUser? currentUser,
    ICorrelationContext? correlation = null,
    OutboxWriter? outbox = null) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context)
        {
            var pending = AddAuditRows(context);
            outbox?.Enqueue(context, pending);
        }

        return base.SavingChanges(eventData, result);
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context)
        {
            var pending = AddAuditRows(context);
            if (outbox is not null)
            {
                // F-52: the integration events join the same transaction as the change and its audit rows (ADR 0006).
                await outbox.EnqueueAsync(context, pending, cancellationToken);
            }
        }

        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private List<PendingEvents> AddAuditRows(DbContext context)
    {
        var aggregates = context.ChangeTracker.Entries<IHasDomainEvents>()
            .Select(entry => entry.Entity)
            .Where(aggregate => aggregate.DomainEvents.Count > 0)
            .ToList();
        var userId = currentUser?.UserId?.ToString();
        // The request's X-Correlation-ID (F-42); the trace id outside a request (tools, tests).
        var correlationId = correlation?.CorrelationId ?? Activity.Current?.TraceId.ToString();
        var pending = new List<PendingEvents>(aggregates.Count);
        foreach (var aggregate in aggregates)
        {
            var events = aggregate.DomainEvents.ToList();
            foreach (var domainEvent in events)
            {
                context.Add(AuditProjection.ToEntry(domainEvent, userId, correlationId));
            }

            pending.Add(new PendingEvents(aggregate, events));
            aggregate.ClearDomainEvents();
        }

        return pending;
    }
}

/// <summary>Domain event -> AuditLog row, the table in ADR 0007 ("AuditLog as a projection").</summary>
public static class AuditProjection
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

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
}

/// <summary>Values of <c>AuditLog.EntityType</c>.</summary>
public static class AuditEntityTypes
{
    public const string Booking = nameof(Booking);
}
