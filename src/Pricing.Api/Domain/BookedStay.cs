namespace Pricing.Api.Domain;

/// <summary>
/// Projection of one booking for occupancy (services.md 6.2): which room type it holds on which nights. No guest id and
/// no amount: occupancy needs neither. <see cref="StreamVersion"/> is the booking's event count, so a stale or
/// duplicate event (queues are separate, so order is not guaranteed) never overwrites a newer state.
/// </summary>
public sealed class BookedStay
{
    private BookedStay()
    {
        RoomType = string.Empty;
    }

    public BookedStay(Guid bookingId, int hotelId, string roomType, DateOnly checkIn, DateOnly checkOut, bool cancelled, int streamVersion, DateTimeOffset updatedAt)
    {
        BookingId = bookingId;
        RoomType = roomType;
        Apply(hotelId, roomType, checkIn, checkOut, cancelled, streamVersion, updatedAt);
    }

    public Guid BookingId { get; private set; }

    public int HotelId { get; private set; }

    public string RoomType { get; private set; }

    public DateOnly CheckIn { get; private set; }

    public DateOnly CheckOut { get; private set; }

    public bool Cancelled { get; private set; }

    public int StreamVersion { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Takes the event's state if it is newer than what is stored; false for a stale or repeated event.</summary>
    public bool Apply(int hotelId, string roomType, DateOnly checkIn, DateOnly checkOut, bool cancelled, int streamVersion, DateTimeOffset updatedAt)
    {
        if (streamVersion <= StreamVersion)
        {
            return false;
        }

        HotelId = hotelId;
        RoomType = roomType;
        CheckIn = checkIn;
        CheckOut = checkOut;
        Cancelled = cancelled;
        StreamVersion = streamVersion;
        UpdatedAt = updatedAt;
        return true;
    }
}

/// <summary>One room as booking-api reports it (<c>/internal/rooms</c>); only <c>Active</c> rooms are sellable.</summary>
public sealed class InventoryRoom
{
    private InventoryRoom()
    {
        RoomType = string.Empty;
        Status = string.Empty;
    }

    public InventoryRoom(int roomId, int hotelId, string roomType, string status)
    {
        RoomId = roomId;
        HotelId = hotelId;
        RoomType = roomType;
        Status = status;
    }

    public const string ActiveStatus = "Active";

    public int RoomId { get; private set; }

    public int HotelId { get; private set; }

    public string RoomType { get; private set; }

    public string Status { get; private set; }

    public void Update(int hotelId, string roomType, string status)
    {
        HotelId = hotelId;
        RoomType = roomType;
        Status = status;
    }
}

public static class RoomTypes
{
    public static readonly IReadOnlyList<string> All = ["Standard", "Deluxe", "Suite"];
}
