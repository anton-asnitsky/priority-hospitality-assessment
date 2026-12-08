using Booking.Application.Preferences;
using Booking.Domain.Preferences;
using Booking.Infrastructure.Guests;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Booking.Infrastructure.Preferences;

/// <summary>EF Core adapter of <see cref="IGuestPreferencesRepository"/>; saved by the request's <c>BookingStore</c> unit of work.</summary>
internal sealed class GuestPreferencesStore(BookingDbContext db) : IGuestPreferencesRepository
{
    public async Task<IGuestLockScope> BeginChangeAsync(Guid guestId, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await GuestStore.LockGuestAsync(db, guestId, cancellationToken);
            return new LockScope(transaction);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public Task<GuestPreferences?> FindAsync(Guid guestId, CancellationToken cancellationToken) =>
        db.GuestPreferences.SingleOrDefaultAsync(p => p.GuestId == guestId, cancellationToken);

    public void Add(GuestPreferences preferences) => db.GuestPreferences.Add(preferences);

    public void Remove(GuestPreferences preferences) => db.GuestPreferences.Remove(preferences);

    private sealed class LockScope(IDbContextTransaction transaction) : IGuestLockScope
    {
        public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
