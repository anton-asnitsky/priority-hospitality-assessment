namespace Analytics.Api.Domain;

/// <summary>
/// One booking as the dashboard needs it (services.md 6.4 <c>BookingFacts</c>): hotel, room type, nights, amount and when
/// it was booked and cancelled. No guest id and no room number: aggregates need neither, so a <c>GuestErased</c> event
/// leaves nothing to erase here (ADR 0015).
/// </summary>
/// <remarks>
/// Events of one booking arrive on separate queues, so their order is not guaranteed. The current state (dates, room
/// type, amount, cancelled) follows the highest <see cref="StreamVersion"/>, so a stale event never overwrites a newer
/// one. <see cref="BookedAt"/> and <see cref="CancelledAt"/> are facts that never change once they happened, so they
/// are kept from whichever event carries them, even a stale one.
/// </remarks>
public sealed class BookingFact
{
    private BookingFact()
    {
        RoomType = string.Empty;
        Currency = string.Empty;
    }

    public BookingFact(Guid bookingId) : this()
    {
        BookingId = bookingId;
    }

    public Guid BookingId { get; private set; }

    public int HotelId { get; private set; }

    public string RoomType { get; private set; }

    public DateOnly CheckIn { get; private set; }

    public DateOnly CheckOut { get; private set; }

    public int Nights { get; private set; }

    /// <summary>The booking's total for its current stay, in <see cref="Currency"/>.</summary>
    public decimal TotalAmount { get; private set; }

    public string Currency { get; private set; }

    public bool Cancelled { get; private set; }

    /// <summary>When the booking was created (<c>BookingCreated.occurredAt</c>); null until that event arrives.</summary>
    public DateTimeOffset? BookedAt { get; private set; }

    /// <summary>When the booking was cancelled (<c>BookingCancelled.cancelledAt</c>).</summary>
    public DateTimeOffset? CancelledAt { get; private set; }

    public int StreamVersion { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Applies one event; false when it changed nothing (a duplicate, or stale with no new fact).</summary>
    public bool Apply(BookingChange change, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(change);
        var changed = false;
        if (change.BookedAt is { } bookedAt && BookedAt is null)
        {
            BookedAt = bookedAt;
            changed = true;
        }

        if (change.CancelledAt is { } cancelledAt && CancelledAt is null)
        {
            CancelledAt = cancelledAt;
            changed = true;
        }

        if (change.StreamVersion > StreamVersion)
        {
            HotelId = change.HotelId;
            RoomType = change.RoomType;
            CheckIn = change.CheckIn;
            CheckOut = change.CheckOut;
            Nights = change.Nights;
            TotalAmount = change.TotalAmount;
            Currency = change.Currency;
            Cancelled = change.Cancelled;
            StreamVersion = change.StreamVersion;
            changed = true;
        }

        if (changed)
        {
            UpdatedAt = now;
        }

        return changed;
    }
}

/// <summary>A booking's state as one event describes it, plus the one-time fact (booked or cancelled at) it carries.</summary>
public sealed record BookingChange(
    Guid BookingId,
    int HotelId,
    string RoomType,
    DateOnly CheckIn,
    DateOnly CheckOut,
    int Nights,
    decimal TotalAmount,
    string Currency,
    bool Cancelled,
    int StreamVersion,
    DateTimeOffset? BookedAt,
    DateTimeOffset? CancelledAt);

/// <summary>One room as booking-api reports it (<c>/internal/rooms</c>); only <c>Active</c> rooms count as sellable.</summary>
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
