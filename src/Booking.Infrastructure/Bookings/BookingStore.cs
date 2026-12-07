using Booking.Application.Abstractions;
using Booking.Domain.Rooms;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Infrastructure.Bookings;

/// <summary>EF Core adapters of the booking ports; one <see cref="BookingDbContext"/> per request is the unit of work.</summary>
public sealed class BookingStore(BookingDbContext db) : IBookingRepository, IReferenceData, IUnitOfWork
{
    public void Add(BookingEntity booking) => db.Bookings.Add(booking);

    public Task<BookingEntity?> FindAsync(Guid bookingId, CancellationToken cancellationToken) =>
        db.Bookings.SingleOrDefaultAsync(b => b.Id == bookingId, cancellationToken);

    public Task<Room?> FindRoomAsync(int roomId, CancellationToken cancellationToken) =>
        db.Rooms.AsNoTracking().SingleOrDefaultAsync(r => r.Id == roomId, cancellationToken);

    public Task<bool> GuestExistsAsync(Guid guestId, CancellationToken cancellationToken) =>
        db.Guests.AnyAsync(g => g.Id == guestId, cancellationToken);

    /// <summary>Lock namespace of <c>pg_advisory_xact_lock(int, int)</c> for per-room booking writes.</summary>
    public const int RoomLockNamespace = 0x0B00C;

    /// <summary>How often a deadlocked save is retried before the 409 <c>concurrency_conflict</c> fallback.</summary>
    public const int DeadlockRetries = 3;

    /// <summary>
    /// Concurrent inserts checked by one exclusion constraint can deadlock (40P01: each waits for the other's
    /// conflicting index entry), which a stress test of 20 parallel requests per room showed (F-13 review).
    /// Writers of the same room therefore queue on a transaction-scoped advisory lock per room, taken in room
    /// order; the exclusion constraint still decides the outcome (ADR 0005). A deadlock that still happens is
    /// retried: the transaction rolled back and the entities are still Added.
    /// </summary>
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await SaveOnceAsync(cancellationToken);
                return;
            }
            catch (Exception exception) when (attempt <= DeadlockRetries && PersistenceErrorTranslator.IsDeadlock(exception))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25) * attempt), cancellationToken);
            }
        }
    }

    private async Task SaveOnceAsync(CancellationToken cancellationToken)
    {
        var rooms = db.ChangeTracker.Entries<BookingEntity>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified)
            .Select(e => e.Entity.RoomId)
            .Distinct()
            .Order()
            .ToList();
        if (rooms.Count == 0)
        {
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        foreach (var roomId in rooms)
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({RoomLockNamespace}, {roomId})", cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
