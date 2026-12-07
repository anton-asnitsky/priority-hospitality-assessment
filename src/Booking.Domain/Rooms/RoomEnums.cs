namespace Booking.Domain.Rooms;

/// <summary>Room category (R-11). Stored as text.</summary>
public enum RoomType
{
    Standard,
    Deluxe,
    Suite,
}

/// <summary>Operational state of a room (R-11). Stored as text.</summary>
public enum RoomStatus
{
    Active,
    Maintenance,
    OutOfService,
}
