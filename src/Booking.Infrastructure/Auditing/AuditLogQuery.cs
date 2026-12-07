using System.Text.Json;
using Booking.Application.Audit;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Booking.Infrastructure.Auditing;

/// <summary>
/// <see cref="IAuditLogQuery"/> with LINQ (ADR 0018). An entity filter is served by the
/// <c>(EntityType, EntityId, Timestamp)</c> index; <c>Id</c> breaks ties so pages never overlap or skip rows.
/// <c>booking_app</c> holds SELECT on <c>AuditLog</c> (INSERT and SELECT only, T-32).
/// </summary>
public sealed class AuditLogQuery(BookingDbContext db) : IAuditLogQuery
{
    public async Task<(IReadOnlyList<AuditLogRecord> Items, int TotalCount)> FindAsync(
        GetAuditLog filter, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var entries = db.AuditLog.AsNoTracking();
        if (filter.EntityType is { } entityType)
        {
            entries = entries.Where(e => e.EntityType == entityType);
        }

        if (filter.EntityId is { } entityId)
        {
            entries = entries.Where(e => e.EntityId == entityId);
        }

        if (filter.From is { } from)
        {
            var fromUtc = from.ToUniversalTime();
            entries = entries.Where(e => e.Timestamp >= fromUtc);
        }

        if (filter.To is { } to)
        {
            var toUtc = to.ToUniversalTime();
            entries = entries.Where(e => e.Timestamp < toUtc);
        }

        var total = await entries.CountAsync(cancellationToken);
        if (total == 0 || skip >= total)
        {
            return ([], total);
        }

        var page = await entries
            .OrderByDescending(e => e.Timestamp)
            .ThenByDescending(e => e.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);
        return ([.. page.Select(ToRecord)], total);
    }

    private static AuditLogRecord ToRecord(AuditLogEntry entry)
    {
        JsonElement? changes = null;
        if (entry.Changes is { } json)
        {
            using var document = JsonDocument.Parse(json);
            changes = document.RootElement.Clone();
        }

        return new AuditLogRecord(
            entry.Id, entry.Action, entry.EntityType, entry.EntityId, entry.UserId, entry.Timestamp.ToUniversalTime(), changes, entry.CorrelationId);
    }
}
