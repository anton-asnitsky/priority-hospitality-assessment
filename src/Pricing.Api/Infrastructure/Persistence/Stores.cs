using Microsoft.EntityFrameworkCore;
using Npgsql;
using Pricing.Api.Application;
using Pricing.Api.Domain;

namespace Pricing.Api.Infrastructure.Persistence;

/// <summary>Occupancy per night from the active stays overlapping the request and the sellable inventory.</summary>
internal sealed class OccupancyReader(PricingDbContext db) : IOccupancyReader
{
    public async Task<IReadOnlyDictionary<DateOnly, Occupancy>> ReadAsync(
        int hotelId, string roomType, DateOnly checkIn, DateOnly checkOut, CancellationToken cancellationToken)
    {
        var sellable = await db.RoomInventory.AsNoTracking()
            .CountAsync(r => r.HotelId == hotelId && r.RoomType == roomType && r.Status == InventoryRoom.ActiveStatus, cancellationToken);
        var stays = await db.BookedStays.AsNoTracking()
            .Where(s => s.HotelId == hotelId && s.RoomType == roomType && !s.Cancelled && s.CheckIn < checkOut && s.CheckOut > checkIn)
            .Select(s => new { s.CheckIn, s.CheckOut })
            .ToListAsync(cancellationToken);

        var result = new Dictionary<DateOnly, Occupancy>();
        for (var night = checkIn; night < checkOut; night = night.AddDays(1))
        {
            result[night] = new Occupancy(stays.Count(s => s.CheckIn <= night && s.CheckOut > night), sellable);
        }

        return result;
    }
}

/// <summary>
/// Upserts a stay when the event is newer than the stored one. Two queues may deliver events of the same booking at
/// once. For a new booking the loser of the insert race gets a unique violation; for an existing one the loser's
/// UPDATE matches no row because <see cref="BookedStay.StreamVersion"/> is a concurrency token. Both are transient:
/// the consumer retries, re-reads the row and applies the event only if it is still newer.
/// </summary>
internal sealed class StayStore(PricingDbContext db, TimeProvider time) : IStayStore
{
    public async Task<bool> ApplyAsync(StayChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        var now = time.GetUtcNow();
        var stay = await db.BookedStays.SingleOrDefaultAsync(s => s.BookingId == change.BookingId, cancellationToken);
        if (stay is null)
        {
            db.BookedStays.Add(new BookedStay(change.BookingId, change.HotelId, change.RoomType, change.CheckIn, change.CheckOut, change.Cancelled, change.StreamVersion, now));
        }
        else if (!stay.Apply(change.HotelId, change.RoomType, change.CheckIn, change.CheckOut, change.Cancelled, change.StreamVersion, now))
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

/// <summary>
/// Replaces the mirrored inventory in one transaction. If two replicas reload at the same moment, both may insert the
/// same new <c>RoomId</c>; the loser's transaction rolls back on the primary key and its next scheduled reload succeeds.
/// That is harmless (the winner wrote the same data), so no lock is taken.
/// </summary>
internal sealed class InventoryStore(PricingDbContext db) : IInventoryStore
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

/// <summary>Deletes stays that ended more than a week ago: past nights are never quoted. Runs hourly.</summary>
internal sealed partial class StayCleanup(IServiceScopeFactory scopes, TimeProvider time, ILogger<StayCleanup> logger) : BackgroundService
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    public async Task<int> PurgeAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PricingDbContext>();
        var cutoff = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime - Retention);
        return await db.BookedStays.Where(s => s.CheckOut < cutoff).ExecuteDeleteAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), time);
        do
        {
            try
            {
                var purged = await PurgeAsync(stoppingToken);
                LogPurged(logger, purged);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPurgeFailed(logger, ex.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(EventId = 5411, Level = LogLevel.Debug, Message = "Purged {Count} past stays")]
    private static partial void LogPurged(ILogger logger, int count);

    [LoggerMessage(EventId = 5412, Level = LogLevel.Warning, Message = "Stay purge failed ({Error}); next try in an hour")]
    private static partial void LogPurgeFailed(ILogger logger, string error);
}

/// <summary>Readiness: the migrated schema is readable as <c>pricing_app</c>.</summary>
internal sealed class PricingDatabaseHealthCheck(IServiceScopeFactory scopes) : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    public const string Name = "pricing-db";

    public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
        Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<PricingDbContext>().RoomInventory.AnyAsync(cancellationToken);
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return new Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult(context.Registration.FailureStatus, ex.GetType().Name);
        }
    }
}
