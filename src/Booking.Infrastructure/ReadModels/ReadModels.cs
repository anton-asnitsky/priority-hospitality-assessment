using Booking.Domain.Bookings;
using Booking.Domain.Rooms;

namespace Booking.Infrastructure.ReadModels;

/// <summary>
/// F-55 (B-22, ADR 0007): one row per booked night of a non-cancelled booking. Serves availability search
/// (<c>public.available_rooms</c>); the double-booking guarantee stays the exclusion constraint on <c>Bookings</c>.
/// </summary>
public sealed class RoomNightOccupancy
{
    public int RoomId { get; set; }

    public DateOnly Night { get; set; }

    public Guid BookingId { get; set; }
}

/// <summary>
/// F-55 (B-22, ADR 0007): a booking as the guest history shows it, denormalised with its room, so
/// <c>GET /api/guests/{id}/bookings</c> reads one table without a join.
/// </summary>
public sealed class GuestBookingHistory
{
    public Guid BookingId { get; set; }

    public Guid GuestId { get; set; }

    public int RoomId { get; set; }

    public int HotelId { get; set; }

    public required string RoomNumber { get; set; }

    public RoomType RoomType { get; set; }

    public DateOnly CheckIn { get; set; }

    public DateOnly CheckOut { get; set; }

    public int Nights { get; set; }

    public BookingStatus Status { get; set; }

    public decimal TotalAmount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Names of the read-model schema and its objects.</summary>
public static class ReadModelNames
{
    /// <summary>Owned by <c>booking_migrator</c>; <c>booking_app</c> has <c>USAGE</c> only.</summary>
    public const string Schema = "read";

    /// <summary>Primary key of <see cref="RoomNightOccupancy"/>: a second guard against two bookings of one room-night.</summary>
    public const string OccupancyKey = "PK_RoomNightOccupancy";
}
