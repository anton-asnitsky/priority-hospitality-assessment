using Booking.Application.Preferences;
using Booking.Domain.Bookings;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Booking.Infrastructure.Preferences;

/// <summary><see cref="IGuestPreferencesQuery"/>: the <c>GuestPreferences</c> row and the guest's bookings.</summary>
internal sealed class GuestPreferencesQuery(BookingDbContext db) : IGuestPreferencesQuery
{
    public async Task<GuestPreferencesDto?> FindAsync(Guid guestId, CancellationToken cancellationToken)
    {
        var row = await db.GuestPreferences.AsNoTracking().SingleOrDefaultAsync(p => p.GuestId == guestId, cancellationToken);
        return row is null ? null : GuestPreferencesDto.From(row);
    }

    public Task<bool> GuestHasStaySinceAsync(
        Guid guestId, DateOnly checkOutFrom, IReadOnlyCollection<int> hotelIds, CancellationToken cancellationToken) =>
        db.Bookings.AsNoTracking().AnyAsync(
            b => b.GuestId == guestId && b.Status != BookingStatus.Cancelled && b.CheckOut >= checkOutFrom && hotelIds.Contains(b.HotelId),
            cancellationToken);
}
