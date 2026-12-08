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

/// <summary>
/// F-71: <c>LoyaltyTierChanged</c> that promoted the guest: one e-mail with the new tier (services.md 6.3). Tiers are
/// coded values; the balance is a number. A demotion or an unknown tier is <see cref="IgnoredEvent"/>: no e-mail.
/// </summary>
public sealed record TierUpgradeMail(Guid EventId, string EventType, Guid GuestId, string? PreviousTier, string Tier, int PointsBalance)
    : WorkerEvent(EventId, EventType);

/// <summary>A valid event this worker has nothing to do for (a loyalty demotion): acknowledged without an e-mail.</summary>
public sealed record IgnoredEvent(Guid EventId, string EventType) : WorkerEvent(EventId, EventType);
