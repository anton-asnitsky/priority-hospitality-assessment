using Booking.Domain.Common;

namespace Booking.Domain.Bookings;

/// <summary>A booking was confirmed (ADR 0007: AuditLog <c>Created</c>; from M5 also an integration event).</summary>
public sealed record BookingCreated(
    Guid BookingId,
    Guid GuestId,
    int RoomId,
    DateOnly CheckIn,
    DateOnly CheckOut,
    decimal TotalAmount,
    DateTimeOffset OccurredAt) : IDomainEvent;
