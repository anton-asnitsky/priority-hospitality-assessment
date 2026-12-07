using Notification.Worker.Domain;

namespace Notification.Worker.Application;

/// <summary>A stay as an e-mail shows it.</summary>
public sealed record StayDetails(string RoomNumber, string RoomType, DateOnly CheckIn, DateOnly CheckOut, int Nights, decimal TotalAmount);

/// <summary>What an e-mail about a booking says, independent of the event version it came from.</summary>
public sealed record BookingMail(
    Guid EventId,
    string EventType,
    NotificationKind Kind,
    Guid BookingId,
    Guid GuestId,
    StayDetails Stay,
    string Currency,
    StayDetails? PreviousStay = null);
