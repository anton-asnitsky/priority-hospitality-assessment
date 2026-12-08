using Analytics.Api.Application;
using Analytics.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Analytics.Api.Infrastructure.Persistence;

/// <summary>
/// Upserts a booking fact. Two queues may deliver events of the same booking at once. For a new booking the loser of
/// the insert race gets a unique violation; for an existing one the loser's UPDATE matches no row because
/// <see cref="BookingFact.UpdatedAt"/> is a concurrency token. Both are transient: the consumer retries, re-reads the
/// row and applies the event again, which keeps the newer state and adds any one-time fact the event carries.
/// </summary>
internal sealed class BookingFactStore(AnalyticsDbContext db, TimeProvider time) : IBookingFactStore
{
    public async Task<bool> ApplyAsync(BookingChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        var now = time.GetUtcNow();
        var fact = await db.BookingFacts.SingleOrDefaultAsync(f => f.BookingId == change.BookingId, cancellationToken);
        if (fact is null)
        {
            fact = new BookingFact(change.BookingId);
            fact.Apply(change, now);
            db.BookingFacts.Add(fact);
        }
        else if (!fact.Apply(change, now))
        {
            return false;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            throw new InvalidOperationException("A concurrent event inserted the same booking; retrying.", ex);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            db.ChangeTracker.Clear();
            throw new InvalidOperationException("A concurrent event updated the same booking; retrying.", ex);
        }
    }
}

/// <summary>Reads for the reports; every query is filtered by hotel and bounded by the range.</summary>
internal sealed class AnalyticsReader(AnalyticsDbContext db) : IAnalyticsReader
{
    public Task<int> CountSellableRoomsAsync(int hotelId, CancellationToken cancellationToken) =>
        db.RoomInventory.AsNoTracking().CountAsync(r => r.HotelId == hotelId && r.Status == InventoryRoom.ActiveStatus, cancellationToken);

    public async Task<IReadOnlyList<StayRow>> ListActiveStaysAsync(int hotelId, DayRange range, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(range);
        var endExclusive = range.To.AddDays(1);
        return await db.BookingFacts.AsNoTracking()
            .Where(f => f.HotelId == hotelId && !f.Cancelled && f.CheckIn < endExclusive && f.CheckOut > range.From)
            .Select(f => new StayRow(f.RoomType, f.CheckIn, f.CheckOut, f.Nights, f.TotalAmount, f.Currency))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<EventTimes>> ListEventTimesAsync(int hotelId, DateTimeOffset startUtc, DateTimeOffset endUtc, CancellationToken cancellationToken) =>
        await db.BookingFacts.AsNoTracking()
            .Where(f => f.HotelId == hotelId
                && ((f.BookedAt >= startUtc && f.BookedAt < endUtc) || (f.CancelledAt >= startUtc && f.CancelledAt < endUtc)))
            .Select(f => new EventTimes(f.BookedAt, f.CancelledAt))
            .ToListAsync(cancellationToken);
}

/// <summary>
/// Replaces the mirrored inventory in one transaction, as pricing-api does. Two replicas reloading at once may both
/// insert the same new <c>RoomId</c>; the loser rolls back on the primary key and its next reload succeeds.
/// </summary>
internal sealed class InventoryStore(AnalyticsDbContext db) : IInventoryStore
{
    public async Task ReplaceAsync(IReadOnlyList<InventoryRoom> rooms, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var stored = await db.RoomInventory.ToDictionaryAsync(r => r.RoomId, cancellationToken);
        foreach (var room in rooms)
        {
            if (stored.Remove(room.RoomId, out var existing))
            {
                existing.Update(room.HotelId, room.RoomType, room.Status);
            }
            else
            {
                db.RoomInventory.Add(room);
            }
        }

        db.RoomInventory.RemoveRange(stored.Values);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

/// <summary>Readiness: the migrated schema is readable as <c>analytics_app</c>.</summary>
internal sealed class AnalyticsDatabaseHealthCheck(IServiceScopeFactory scopes) : IHealthCheck
{
    public const string Name = "analytics-db";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>().RoomInventory.AnyAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, ex.GetType().Name);
        }
    }
}
