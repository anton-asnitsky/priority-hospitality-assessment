using Booking.Domain.Bookings;
using Booking.Domain.Rooms;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.Application.Bookings;

/// <summary>OpenAPI <c>Booking</c>.</summary>
public sealed record BookingDto(
    Guid Id,
    Guid GuestId,
    int RoomId,
    string RoomNumber,
    RoomType RoomType,
    DateOnly CheckIn,
    DateOnly CheckOut,
    int Nights,
    BookingStatus Status,
    decimal TotalAmount,
    string Currency,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int HotelId = Room.DefaultHotelId)
{
    /// <summary>Bookings are priced in US dollars (A-02); the Pricing service keeps USD from M5.</summary>
    public const string DefaultCurrency = "USD";

    public static BookingDto From(BookingEntity booking, Room room, string currency = DefaultCurrency)
    {
        ArgumentNullException.ThrowIfNull(booking);
        ArgumentNullException.ThrowIfNull(room);
        return new(
            booking.Id,
            booking.GuestId,
            booking.RoomId,
            room.RoomNumber,
            room.RoomType,
            booking.CheckIn,
            booking.CheckOut,
            booking.Stay.Nights,
            booking.Status,
            booking.TotalAmount,
            currency,
            booking.CreatedAt,
            booking.UpdatedAt,
            booking.HotelId);
    }
}

/// <summary>Errors of the booking use cases; codes and titles as in the OpenAPI contract.</summary>
public static class BookingErrors
{
    /// <summary>D-08: the same <c>Idempotency-Key</c> with a different request (HTTP 422).</summary>
    public static readonly Domain.Common.DomainError IdempotencyKeyReused =
        Domain.Common.DomainError.Unprocessable("idempotency_key_reused", "Idempotency key reused with a different request");

    /// <summary>F-72: Staff acting at a hotel outside their <c>hotel_ids</c> (HTTP 403).</summary>
    public static readonly Domain.Common.DomainError NotYourHotel =
        Domain.Common.DomainError.Forbidden("forbidden", "Forbidden");

    public static readonly Domain.Common.DomainError RoomNotFound =
        Domain.Common.DomainError.NotFound("room_not_found", "Room not found");

    public static readonly Domain.Common.DomainError GuestNotFound =
        Domain.Common.DomainError.NotFound("guest_not_found", "Guest not found");

    public static readonly Domain.Common.DomainError RoomNotBookable =
        Domain.Common.DomainError.Conflict("room_unavailable", "Room is not available for the requested dates");

    public static readonly Domain.Common.DomainError BookingNotFound =
        Domain.Common.DomainError.NotFound("booking_not_found", "Booking not found");

    /// <summary>Another guest's booking (ADR 0014, D-04: 403, not 404).</summary>
    public static readonly Domain.Common.DomainError NotYourBooking =
        Domain.Common.DomainError.Forbidden("forbidden", "Forbidden");

    public static readonly Domain.Common.DomainError NotYourGuestId =
        Domain.Common.DomainError.Forbidden("forbidden", "Forbidden");
}
