using Booking.Domain.Common;

namespace Booking.Domain.Bookings;

/// <summary>
/// A booking was confirmed (ADR 0007: AuditLog <c>Created</c>; from M5 also an integration event). With
/// <see cref="BookingUpdated"/> and <see cref="BookingCancelled"/> it carries every field of the booking row, so the
/// event store can be replayed into the row (F-54).
/// </summary>
public sealed record BookingCreated(
    Guid BookingId,
    Guid GuestId,
    int RoomId,
    DateOnly CheckIn,
    DateOnly CheckOut,
    decimal TotalAmount,
    DateTimeOffset OccurredAt,
    int HotelId = Rooms.Room.DefaultHotelId,
    PriceSource PriceSource = PriceSource.Static) : IDomainEvent;

/// <summary>Room, dates and total of a booking at one point in time, with the hotel and the source of the total.</summary>
public sealed record BookingStay(
    int RoomId, DateOnly CheckIn, DateOnly CheckOut, decimal TotalAmount, int HotelId = Rooms.Room.DefaultHotelId, PriceSource PriceSource = PriceSource.Static);

/// <summary>F-14: room and/or dates changed; the total was recalculated.</summary>
public sealed record BookingUpdated(Guid BookingId, Guid GuestId, BookingStay Previous, BookingStay Current, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>F-15: the booking was cancelled; its nights are free again (the exclusion constraint skips cancelled rows).</summary>
public sealed record BookingCancelled(Guid BookingId, Guid GuestId, int RoomId, DateOnly CheckIn, DateOnly CheckOut, DateTimeOffset OccurredAt) : IDomainEvent;
