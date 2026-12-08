using Booking.Application.Guests;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Booking.Infrastructure.Guests;

internal sealed class GuestContactQuery(BookingDbContext db) : IGuestContactQuery
{
    public Task<GuestContactDto?> FindAsync(Guid guestId, CancellationToken cancellationToken) =>
        db.Guests.AsNoTracking()
            .Where(g => g.Id == guestId)
            .Select(g => new GuestContactDto(g.Id, g.Email, g.FirstName) { Erased = g.ErasedAt != null })
            .SingleOrDefaultAsync(cancellationToken);
}
