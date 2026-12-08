using System.Diagnostics;
using System.Text.Json;
using Booking.Contracts;
using BuildingBlocks.Messaging;
using Loyalty.Api.Application;
using Loyalty.Api.Domain;
using Loyalty.Api.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Loyalty.Api.Infrastructure.Persistence;

/// <summary>The correlation id of the request or delivery being handled (F-42), for the events it causes.</summary>
public sealed class CorrelationScope
{
    public string? Id { get; set; }
}

/// <summary>Whether tier changes go to the outbox: only with a broker (P3), so nothing accumulates without one.</summary>
public sealed record OutboxSwitch(bool Enabled);

/// <summary>
/// The write side: one DbContext per unit of work, committed by one <c>SaveChanges</c> (a single transaction) with the
/// outbox rows. A concurrent writer surfaces as a unique violation (two first events of one booking or member) or an
/// <c>xmin</c> conflict (two updates of one member or booking); both become <see cref="ConcurrentUpdateException"/>, and
/// the consumer retries the delivery on fresh rows.
/// </summary>
internal sealed class LoyaltyStore(LoyaltyDbContext db, CorrelationScope correlation, OutboxSwitch outbox) : ILoyaltyStore
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public IReadOnlyList<TierRule> Rules { get; private set; } = [];

    public async Task LoadRulesAsync(CancellationToken cancellationToken)
    {
        if (Rules.Count == 0)
        {
            Rules = await db.TierRules.AsNoTracking().OrderBy(r => r.Rank).ToListAsync(cancellationToken);
        }
    }

    public Task<Member?> FindMemberAsync(Guid guestId, CancellationToken cancellationToken) =>
        db.Members.SingleOrDefaultAsync(m => m.GuestId == guestId, cancellationToken);

    public void AddMember(Member member) => db.Members.Add(member);

    public Task<BookingAccrual?> FindAccrualAsync(Guid bookingId, CancellationToken cancellationToken) =>
        db.BookingAccruals.SingleOrDefaultAsync(a => a.BookingId == bookingId, cancellationToken);

    public void AddAccrual(BookingAccrual accrual) => db.BookingAccruals.Add(accrual);

    public void AddEntry(LedgerEntry entry) => db.PointsLedger.Add(entry);

    public async Task<IReadOnlyList<BookingAccrual>> ListAccrualsAsync(Guid guestId, CancellationToken cancellationToken)
    {
        // Tracked query: the stored rows come back as the tracked instances, so a change made in this unit of work is
        // seen; a row added in it is not in the database yet and is taken from the change tracker.
        var stored = await db.BookingAccruals.Where(a => a.GuestId == guestId).ToListAsync(cancellationToken);
        var added = db.ChangeTracker.Entries<BookingAccrual>()
            .Where(e => e.State == EntityState.Added && e.Entity.GuestId == guestId)
            .Select(e => e.Entity);
        return [.. stored.Union(added)];
    }

    public async Task<int> SumManualPointsAsync(Guid guestId, CancellationToken cancellationToken)
    {
        var stored = await db.PointsLedger
            .Where(e => e.GuestId == guestId && e.Kind == LedgerKinds.Manual)
            .SumAsync(e => (long)e.Points, cancellationToken);
        var added = db.ChangeTracker.Entries<LedgerEntry>()
            .Where(e => e.State == EntityState.Added && e.Entity.GuestId == guestId && e.Entity.Kind == LedgerKinds.Manual)
            .Sum(e => (long)e.Entity.Points);
        return (int)Math.Clamp(stored + added, int.MinValue, int.MaxValue);
    }

    public void Publish(TierChange change, Guid? causationId)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (!outbox.Enabled)
        {
            return;
        }

        var eventId = Guid.CreateVersion7(change.EffectiveAt);
        var correlationId = Bounded(correlation.Id) ?? Bounded(Activity.Current?.TraceId.ToString()) ?? eventId.ToString("N");
        var data = new LoyaltyTierChangedV1(change.GuestId, change.PreviousTier, change.Tier, change.PointsBalance, change.EffectiveAt);
        var envelope = new EventEnvelope(
            eventId,
            LoyaltyEvents.TierChanged,
            Version: 1,
            change.EffectiveAt.ToUniversalTime(),
            correlationId,
            causationId?.ToString(),
            LoyaltyEvents.Producer,
            LoyaltyEvents.StreamId(change.GuestId),
            change.StreamVersion,
            JsonSerializer.SerializeToElement(data, Json));
        db.OutboxMessages.Add(new OutboxMessage
        {
            EventId = eventId,
            EventType = LoyaltyEvents.TierChanged,
            RoutingKey = LoyaltyEvents.TierChangedRoutingKey,
            Payload = JsonSerializer.Serialize(envelope, Json),
            Headers = JsonSerializer.Serialize(TraceHeaders(correlationId), Json),
            OccurredAt = envelope.OccurredAt,
            NextAttemptAt = envelope.OccurredAt,
        });
    }

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            db.ChangeTracker.Clear();
            throw new ConcurrentUpdateException("A concurrent write changed the same member or booking; retrying.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            throw new ConcurrentUpdateException("A concurrent write added the same member, booking or event; retrying.", ex);
        }
    }

    public async Task<IReadOnlyList<Guid>> ListMembersToPostAsync(DateOnly today, int limit, CancellationToken cancellationToken) =>
        await db.Members.AsNoTracking()
            .Where(m => m.NextPostingOn != null && m.NextPostingOn <= today && m.ErasedAt == null)
            .OrderBy(m => m.NextPostingOn)
            .Select(m => m.GuestId)
            .Take(limit)
            .ToListAsync(cancellationToken);

    private static string? Bounded(string? value) =>
        string.IsNullOrEmpty(value) || value.Length > 64 || !value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? null : value;

    private static Dictionary<string, string> TraceHeaders(string correlationId)
    {
        var headers = new Dictionary<string, string>(StringComparer.Ordinal) { [MessageHeaders.CorrelationId] = correlationId };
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

/// <summary>Reads for the API; every query is by one guest id and bounded.</summary>
internal sealed class LoyaltyReader(LoyaltyDbContext db) : ILoyaltyReader
{
    public async Task<IReadOnlyList<TierRule>> ListRulesAsync(CancellationToken cancellationToken) =>
        await db.TierRules.AsNoTracking().OrderBy(r => r.Rank).ToListAsync(cancellationToken);

    public Task<Member?> FindMemberAsync(Guid guestId, CancellationToken cancellationToken) =>
        db.Members.AsNoTracking().SingleOrDefaultAsync(m => m.GuestId == guestId, cancellationToken);

    public async Task<(IReadOnlyList<LedgerLine> Lines, int Total)> ListLedgerAsync(Guid guestId, int skip, int take, CancellationToken cancellationToken)
    {
        var total = await db.PointsLedger.CountAsync(e => e.GuestId == guestId, cancellationToken);
        var entries = await db.PointsLedger.AsNoTracking()
            .Where(e => e.GuestId == guestId)
            .OrderByDescending(e => e.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);
        var bookingIds = entries.Where(e => e.BookingId != null).Select(e => e.BookingId!.Value).Distinct().ToList();
        var stays = await db.BookingAccruals.AsNoTracking()
            .Where(a => bookingIds.Contains(a.BookingId))
            .ToDictionaryAsync(a => a.BookingId, a => (a.CheckOut, a.Cancelled), cancellationToken);
        return ([.. entries.Select(e => e.BookingId is { } id && stays.TryGetValue(id, out var stay)
            ? new LedgerLine(e, stay.CheckOut, stay.Cancelled)
            : new LedgerLine(e, null, false))], total);
    }
}

/// <summary>Readiness: the migrated schema is readable as <c>loyalty_app</c>.</summary>
internal sealed class LoyaltyDatabaseHealthCheck(IServiceScopeFactory scopes) : IHealthCheck
{
    public const string Name = "loyalty-db";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<LoyaltyDbContext>().TierRules.AnyAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, ex.GetType().Name);
        }
    }
}
