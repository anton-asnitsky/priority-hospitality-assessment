using Booking.Application.Rooms;
using Booking.Domain.Bookings;
using Booking.Domain.Rooms;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Booking.Infrastructure.Rooms;

/// <summary>
/// <see cref="IAvailabilityQuery"/> over the DBA-owned function <c>public.available_rooms</c> (ADR 0018 rule 2).
/// <c>FromSql</c> sends the dates as parameters; the function is inlined, so the ORDER BY composes into one plan.
/// </summary>
public sealed class AvailabilityQuery(BookingDbContext db) : IAvailabilityQuery
{
    public async Task<IReadOnlyList<Room>> FindAvailableRoomsAsync(int hotelId, StayPeriod stay, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stay);
        var checkIn = stay.CheckIn;
        var checkOut = stay.CheckOut;
        return await db.Rooms
            .FromSql($"SELECT * FROM public.available_rooms({hotelId}, {checkIn}, {checkOut})")
            .AsNoTracking()
            .OrderBy(r => r.RoomNumber)
            .ToListAsync(cancellationToken);
    }
}
