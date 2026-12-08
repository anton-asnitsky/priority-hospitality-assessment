using Notification.Worker.Domain;

namespace Notification.Worker.Application;

/// <summary>A stay as an e-mail shows it.</summary>
public sealed record StayDetails(string RoomNumber, string RoomType, DateOnly CheckIn, DateOnly CheckOut, int Nights, decimal TotalAmount);

/// <summary>An event this worker handles, independent of the version it came from.</summary>
public abstract record WorkerEvent(Guid EventId, string EventType);

/// <summary>F-62: booking-api erased the guest; the send log rows for the guest are deleted (ADR 0015 step 4).</summary>
public sealed record GuestErasure(Guid EventId, string EventType, Guid GuestId) : WorkerEvent(EventId, EventType);

/// <summary>What an e-mail about a booking says, independent of the event version it came from.</summary>
public sealed record BookingMail(
    Guid EventId,
    string EventType,
    NotificationKind Kind,
    Guid BookingId,
    Guid GuestId,
    StayDetails Stay,
    string Currency,
    StayDetails? PreviousStay = null) : WorkerEvent(EventId, EventType);
