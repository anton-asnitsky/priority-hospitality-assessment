using Booking.Application.Guests;
using Booking.Domain.Bookings;
using Booking.Domain.Guests;
using Booking.Infrastructure.Bookings;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Booking.Infrastructure.Guests;

/// <summary>EF Core adapter of <see cref="IGuestRepository"/>; saved by the request's <c>BookingStore</c> unit of work.</summary>
internal sealed class GuestStore(BookingDbContext db) : IGuestRepository
{
    /// <summary>The per-guest transaction lock shared by erasure and new bookings (<see cref="BookingStore.GuestLockNamespace"/>).</summary>
    internal static Task LockGuestAsync(BookingDbContext db, Guid guestId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock({BookingStore.GuestLockNamespace}, hashtext({guestId.ToString()}))", cancellationToken);

    public async Task<IGuestErasureScope> BeginErasureAsync(Guid guestId, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await LockGuestAsync(db, guestId, cancellationToken);
            return new ErasureScope(transaction);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public Task<Guest?> FindAsync(Guid guestId, CancellationToken cancellationToken) =>
        db.Guests.SingleOrDefaultAsync(g => g.Id == guestId, cancellationToken);

    public Task<bool> HasActiveBookingsAsync(Guid guestId, DateOnly today, CancellationToken cancellationToken) =>
        db.Bookings.AnyAsync(
            b => b.GuestId == guestId && b.Status != BookingStatus.Cancelled && b.Status != BookingStatus.CheckedOut && b.CheckOut > today,
            cancellationToken);

    public void AddTombstone(Guid guestId, DateTimeOffset erasedAt) =>
        db.ErasedGuests.Add(new ErasedGuest { GuestId = guestId, ErasedAt = erasedAt });

    private sealed class ErasureScope(IDbContextTransaction transaction) : IGuestErasureScope
    {
        public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}

/// <summary>F-62: a new booking named a guest who was erased while the request waited for the guest's lock.</summary>
public sealed class GuestErasedException : InvalidOperationException
{
    public GuestErasedException()
        : base("The guest was erased.")
    {
    }

    public GuestErasedException(string message)
        : base(message)
    {
    }

    public GuestErasedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
