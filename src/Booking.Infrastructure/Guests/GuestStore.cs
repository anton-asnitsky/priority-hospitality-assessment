using Booking.Application.Guests;
using Booking.Domain.Bookings;
using Booking.Domain.Guests;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Booking.Infrastructure.Guests;

/// <summary>EF Core adapter of <see cref="IGuestRepository"/>; saved by the request's <c>BookingStore</c> unit of work.</summary>
internal sealed class GuestStore(BookingDbContext db) : IGuestRepository
{
    public Task<Guest?> FindAsync(Guid guestId, CancellationToken cancellationToken) =>
        db.Guests.SingleOrDefaultAsync(g => g.Id == guestId, cancellationToken);

    public Task<bool> HasActiveBookingsAsync(Guid guestId, DateOnly today, CancellationToken cancellationToken) =>
        db.Bookings.AnyAsync(
            b => b.GuestId == guestId && b.Status != BookingStatus.Cancelled && b.Status != BookingStatus.CheckedOut && b.CheckOut > today,
            cancellationToken);

    public void AddTombstone(Guid guestId, DateTimeOffset erasedAt) =>
        db.ErasedGuests.Add(new ErasedGuest { GuestId = guestId, ErasedAt = erasedAt });
}
