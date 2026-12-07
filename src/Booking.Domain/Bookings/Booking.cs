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

    private Booking(Guid id, Guid guestId, int roomId, StayPeriod stay, decimal totalAmount, PriceSource priceSource, int hotelId, DateTimeOffset createdAt)
    {
        Id = id;
        GuestId = guestId;
        RoomId = roomId;
        CheckIn = stay.CheckIn;
        CheckOut = stay.CheckOut;
        Status = BookingStatus.Confirmed;
        TotalAmount = totalAmount;
        PriceSource = priceSource;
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

    /// <summary>Where <see cref="TotalAmount"/> came from (ADR 0008).</summary>
    public PriceSource PriceSource { get; private set; }

    public int HotelId { get; private set; }

    /// <summary>UTC instant (D-09).</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>UTC instant (D-09).</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    public StayPeriod Stay => StayPeriod.Create(CheckIn, CheckOut).Value;

    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents;

    public void ClearDomainEvents() => _domainEvents.Clear();

    /// <summary>Creates a confirmed booking with a fresh UUIDv7 id. Availability is checked by the caller and guaranteed by the database.</summary>
    public static Booking Create(
        Guid guestId, int roomId, StayPeriod stay, decimal totalAmount, DateTimeOffset nowUtc, int hotelId = Rooms.Room.DefaultHotelId, PriceSource priceSource = PriceSource.Static)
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

        var booking = new Booking(Guid.CreateVersion7(nowUtc), guestId, roomId, stay, decimal.Round(totalAmount, 2), priceSource, hotelId, nowUtc);
        booking._domainEvents.Add(new BookingCreated(booking.Id, guestId, roomId, stay.CheckIn, stay.CheckOut, booking.TotalAmount, nowUtc, hotelId, priceSource));
        return booking;
    }

    /// <summary>
    /// A booking can be changed (F-14) or cancelled (F-15) while it is <see cref="BookingStatus.Confirmed"/> and its check-in is after the
    /// hotel's today (D-09): the last day for changes is the day before check-in (Anton, 2026-12-07).
    /// </summary>
    public bool IsModifiable(DateOnly hotelToday) => Status == BookingStatus.Confirmed && CheckIn > hotelToday;

    /// <summary>
    /// Replaces room, dates and total (OpenAPI <c>updateBooking</c>). Availability is checked by the caller and
    /// guaranteed by the database (ADR 0005). Records <see cref="BookingUpdated"/> when something changed; an unchanged
    /// stay and total keep their original <see cref="PriceSource"/>.
    /// </summary>
    public Result Change(
        int roomId, StayPeriod stay, decimal totalAmount, PriceSource priceSource, DateOnly hotelToday, DateTimeOffset nowUtc, int hotelId = Rooms.Room.DefaultHotelId)
    {
        ArgumentNullException.ThrowIfNull(stay);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(roomId);
        ArgumentOutOfRangeException.ThrowIfNegative(totalAmount);
        if (nowUtc.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamps are UTC (D-09).", nameof(nowUtc));
        }

        if (!IsModifiable(hotelToday))
        {
            return Result.Failure(BookingDomainErrors.NotModifiable);
        }

        var total = decimal.Round(totalAmount, 2);
        if (roomId == RoomId && stay.CheckIn == CheckIn && stay.CheckOut == CheckOut && total == TotalAmount && hotelId == HotelId)
        {
            return Result.Success();
        }

        var updated = new BookingUpdated(
            Id,
            GuestId,
            new BookingStay(RoomId, CheckIn, CheckOut, TotalAmount, HotelId, PriceSource),
            new BookingStay(roomId, stay.CheckIn, stay.CheckOut, total, hotelId, priceSource),
            nowUtc);
        RoomId = roomId;
        CheckIn = stay.CheckIn;
        CheckOut = stay.CheckOut;
        TotalAmount = total;
        PriceSource = priceSource;
        HotelId = hotelId;
        UpdatedAt = nowUtc;
        _domainEvents.Add(updated);
        return Result.Success();
    }

    /// <summary>
    /// Cancels the booking (F-15, R-09: soft delete). Cancelling a cancelled booking changes nothing and succeeds
    /// (idempotent DELETE). Otherwise the rule for changes applies (<see cref="IsModifiable"/>): the last day to
    /// cancel is the day before check-in in the hotel's time zone (D-09; Anton, 2026-12-07).
    /// </summary>
    /// <returns>True when the booking was cancelled now, false when it already was.</returns>
    public Result<bool> Cancel(DateOnly hotelToday, DateTimeOffset nowUtc)
    {
        if (nowUtc.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamps are UTC (D-09).", nameof(nowUtc));
        }

        if (Status == BookingStatus.Cancelled)
        {
            return Result.Success(false);
        }

        if (!IsModifiable(hotelToday))
        {
            return Result.Failure<bool>(BookingDomainErrors.NotCancellable);
        }

        Status = BookingStatus.Cancelled;
        UpdatedAt = nowUtc;
        _domainEvents.Add(new BookingCancelled(Id, GuestId, RoomId, CheckIn, CheckOut, nowUtc));
        return Result.Success(true);
    }
}

/// <summary>Errors of the booking aggregate; codes as in the OpenAPI contract.</summary>
public static class BookingDomainErrors
{
    public static readonly DomainError NotModifiable =
        DomainError.Conflict("booking_not_modifiable", "Booking can no longer be changed");

    /// <summary>Same code as <see cref="NotModifiable"/> (OpenAPI <c>BookingConflict</c>): checked in, or the check-in day has come.</summary>
    public static readonly DomainError NotCancellable =
        DomainError.Conflict("booking_not_modifiable", "Booking can no longer be cancelled");
}
