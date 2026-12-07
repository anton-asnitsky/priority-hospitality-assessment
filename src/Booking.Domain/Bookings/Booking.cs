using Booking.Domain.Common;

namespace Booking.Domain.Bookings;

/// <summary>
/// The booking aggregate (R-13). F-10 defines its state and creation; changing and cancelling
/// (F-14, F-15) are added by those features. Each change records a domain event (F-18, ADR 0007).
/// </summary>
public sealed class Booking : IHasDomainEvents
{
    private readonly List<IDomainEvent> _domainEvents = [];

    private Booking()
    {
    }

    private Booking(Guid id, Guid guestId, int roomId, StayPeriod stay, decimal totalAmount, int hotelId, DateTimeOffset createdAt)
    {
        Id = id;
        GuestId = guestId;
        RoomId = roomId;
        CheckIn = stay.CheckIn;
        CheckOut = stay.CheckOut;
        Status = BookingStatus.Confirmed;
        TotalAmount = totalAmount;
        HotelId = hotelId;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    /// <summary>UUIDv7, generated in the domain (ADR 0017).</summary>
    public Guid Id { get; private set; }

    public Guid GuestId { get; private set; }

    public int RoomId { get; private set; }

    /// <summary>First night, a hotel-local calendar date (D-09).</summary>
    public DateOnly CheckIn { get; private set; }

    /// <summary>Departure day, not a night of the stay.</summary>
    public DateOnly CheckOut { get; private set; }

    public BookingStatus Status { get; private set; }

    /// <summary>Total price in USD with two decimals (A-02, <c>numeric(10,2)</c>).</summary>
    public decimal TotalAmount { get; private set; }

    public int HotelId { get; private set; }

    /// <summary>UTC instant (D-09).</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>UTC instant (D-09).</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    public StayPeriod Stay => StayPeriod.Create(CheckIn, CheckOut).Value;

    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents;

    public void ClearDomainEvents() => _domainEvents.Clear();

    /// <summary>Creates a confirmed booking with a fresh UUIDv7 id. Availability is checked by the caller and guaranteed by the database.</summary>
    public static Booking Create(Guid guestId, int roomId, StayPeriod stay, decimal totalAmount, DateTimeOffset nowUtc, int hotelId = Rooms.Room.DefaultHotelId)
    {
        ArgumentNullException.ThrowIfNull(stay);
        if (guestId == Guid.Empty)
        {
            throw new ArgumentException("A booking needs a guest.", nameof(guestId));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(roomId);
        ArgumentOutOfRangeException.ThrowIfNegative(totalAmount);
        if (nowUtc.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamps are UTC (D-09).", nameof(nowUtc));
        }

        var booking = new Booking(Guid.CreateVersion7(nowUtc), guestId, roomId, stay, decimal.Round(totalAmount, 2), hotelId, nowUtc);
        booking._domainEvents.Add(new BookingCreated(booking.Id, guestId, roomId, stay.CheckIn, stay.CheckOut, booking.TotalAmount, nowUtc));
        return booking;
    }
}
