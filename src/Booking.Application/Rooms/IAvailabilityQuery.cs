using Booking.Domain.Bookings;
using Booking.Domain.Rooms;

namespace Booking.Application.Rooms;

/// <summary>Read port: active rooms with no non-cancelled booking overlapping the stay (ADR 0003, ADR 0018 rule 2).</summary>
public interface IAvailabilityQuery
{
    /// <returns>Rooms ordered by room number.</returns>
    Task<IReadOnlyList<Room>> FindAvailableRoomsAsync(int hotelId, StayPeriod stay, CancellationToken cancellationToken);
}
