using Booking.Application.Abstractions;
using Booking.Application.Rooms;
using Booking.Domain.Bookings;
using Booking.Domain.Rooms;
using Booking.Infrastructure.Guests;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Infrastructure.Bookings;

/// <summary>EF Core adapters of the booking ports; one <see cref="BookingDbContext"/> per request is the unit of work.</summary>
public sealed class BookingStore(BookingDbContext db, IAvailabilityCache availabilityCache) : IBookingRepository, IReferenceData, IUnitOfWork
{
    public void Add(BookingEntity booking) => db.Bookings.Add(booking);

    public Task<BookingEntity?> FindAsync(Guid bookingId, CancellationToken cancellationToken) =>
        db.Bookings.SingleOrDefaultAsync(b => b.Id == bookingId, cancellationToken);

    public Task<Room?> FindRoomAsync(int roomId, CancellationToken cancellationToken) =>
        db.Rooms.AsNoTracking().SingleOrDefaultAsync(r => r.Id == roomId, cancellationToken);

    /// <summary>F-62: an erased guest no longer exists for new bookings.</summary>
    public Task<bool> GuestExistsAsync(Guid guestId, CancellationToken cancellationToken) =>
        db.Guests.AnyAsync(g => g.Id == guestId && g.ErasedAt == null, cancellationToken);

    /// <summary>Lock namespace of <c>pg_advisory_xact_lock(int, int)</c> for per-room booking writes.</summary>
    public const int RoomLockNamespace = 0x0B00C;

    /// <summary>
    /// F-62: lock namespace of <c>pg_advisory_xact_lock(int, int)</c> per guest, shared with the erasure, so a new
    /// booking and an erasure of the same guest never interleave (the erasure's active-bookings check stays true).
    /// </summary>
    public const int GuestLockNamespace = 0x0B062;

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
        var changedStays = ChangedStays();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await SaveOnceAsync(cancellationToken);
                break;
            }
            catch (Exception exception) when (attempt <= DeadlockRetries && PersistenceErrorTranslator.IsDeadlock(exception))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25) * attempt), cancellationToken);
            }
        }

        // F-51 (ADR 0013): after the commit, never before, so a search cannot re-cache the old state for long.
        // Not cancellable: the change is committed even if the client has gone.
        foreach (var hotel in changedStays.GroupBy(change => change.HotelId))
        {
            await availabilityCache.InvalidateAsync(hotel.Key, hotel.Select(change => change.Stay).ToList(), CancellationToken.None);
        }
    }

    /// <summary>The stays a save changes: a new booking's, and both the old and the new stay of a changed one.</summary>
    private List<(int HotelId, StayPeriod Stay)> ChangedStays()
    {
        var stays = new List<(int HotelId, StayPeriod Stay)>();
        foreach (var entry in db.ChangeTracker.Entries<BookingEntity>())
        {
            if (entry.State is EntityState.Modified)
            {
                var original = entry.OriginalValues;
                stays.Add((
                    original.GetValue<int>(nameof(BookingEntity.HotelId)),
                    StayPeriod.Create(original.GetValue<DateOnly>(nameof(BookingEntity.CheckIn)), original.GetValue<DateOnly>(nameof(BookingEntity.CheckOut))).Value));
            }

            if (entry.State is EntityState.Added or EntityState.Modified)
            {
                stays.Add((entry.Entity.HotelId, entry.Entity.Stay));
            }
        }

        return stays;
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

        var newGuests = db.ChangeTracker.Entries<BookingEntity>()
            .Where(e => e.State is EntityState.Added)
            .Select(e => e.Entity.GuestId)
            .Distinct()
            .Order()
            .ToList();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        foreach (var roomId in rooms)
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({RoomLockNamespace}, {roomId})", cancellationToken);
        }

        // Rooms first, then guests (the erasure takes only its guest's lock, so the order cannot deadlock). Read after
        // the lock: an erasure that committed while this request waited is seen here.
        foreach (var guestId in newGuests)
        {
            await GuestStore.LockGuestAsync(db, guestId, cancellationToken);
        }

        if (newGuests.Count > 0 && await db.Guests.AnyAsync(g => newGuests.Contains(g.Id) && g.ErasedAt != null, cancellationToken))
        {
            throw new GuestErasedException();
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
