namespace Booking.Domain.Rooms;

/// <summary>A bookable room of a hotel (R-11; F-72: room numbers are unique per hotel). Inventory is reference data seeded by migrations.</summary>
public sealed class Room
{
    /// <summary>The Grand Hotel, the hotel of a request that names none (F-72: <see cref="Hotels.Hotel.DefaultId"/>).</summary>
    public const int DefaultHotelId = Hotels.Hotel.DefaultId;

    public const int RoomNumberMaxLength = 10;

    private Room()
    {
        RoomNumber = string.Empty;
    }

    public Room(int id, string roomNumber, RoomType roomType, RoomStatus status = RoomStatus.Active, int hotelId = DefaultHotelId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(roomNumber);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(roomNumber.Length, RoomNumberMaxLength, nameof(roomNumber));

        Id = id;
        RoomNumber = roomNumber;
        RoomType = roomType;
        Status = status;
        HotelId = hotelId;
    }

    public int Id { get; private set; }

    public string RoomNumber { get; private set; }

    public RoomType RoomType { get; private set; }

    public RoomStatus Status { get; private set; }

    public int HotelId { get; private set; }

    /// <summary>Only active rooms can be offered or booked.</summary>
    public bool IsBookable => Status == RoomStatus.Active;
}
