using Booking.Application.Bookings;
using Booking.Domain.Bookings;
using Booking.Domain.Rooms;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Infrastructure.Bookings;

/// <summary>
/// <see cref="IGuestBookingsQuery"/> with LINQ (ADR 0018: simple reads stay in EF Core). Served by the
/// <c>(GuestId, CheckIn)</c> index; <c>Id</c> breaks ties so pages never overlap or skip rows.
/// </summary>
public sealed class GuestBookingsQuery(BookingDbContext db) : IGuestBookingsQuery
{
    public async Task<(IReadOnlyList<(BookingEntity Booking, Room Room)> Items, int TotalCount)> FindAsync(
        Guid guestId, BookingStatus? status, int skip, int take, CancellationToken cancellationToken)
    {
        var bookings = db.Bookings.AsNoTracking().Where(b => b.GuestId == guestId);
        if (status is { } wanted)
        {
            bookings = bookings.Where(b => b.Status == wanted);
        }

        var total = await bookings.CountAsync(cancellationToken);
        if (total == 0 || skip >= total)
        {
            return ([], total);
        }

        var page = await bookings
            .OrderByDescending(b => b.CheckIn)
            .ThenByDescending(b => b.Id)
            .Skip(skip)
            .Take(take)
            .Join(db.Rooms.AsNoTracking(), b => b.RoomId, r => r.Id, (b, r) => new { Booking = b, Room = r })
            .ToListAsync(cancellationToken);
        return ([.. page.Select(row => (row.Booking, row.Room))], total);
    }
}
