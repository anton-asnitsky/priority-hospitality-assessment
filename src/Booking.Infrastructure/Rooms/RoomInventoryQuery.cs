using Booking.Application.Rooms;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Booking.Infrastructure.Rooms;

internal sealed class RoomInventoryQuery(BookingDbContext db) : IRoomInventoryQuery
{
    public async Task<IReadOnlyList<RoomInventoryItemDto>> ListAsync(CancellationToken cancellationToken)
    {
        var rooms = await db.Rooms.AsNoTracking()
            .OrderBy(r => r.HotelId).ThenBy(r => r.Id)
            .Select(r => new { r.HotelId, r.Id, r.RoomNumber, r.RoomType, r.Status })
            .ToListAsync(cancellationToken);
        return rooms.ConvertAll(r => new RoomInventoryItemDto(r.HotelId, r.Id, r.RoomNumber, r.RoomType.ToString(), r.Status.ToString()));
    }
}
