using Booking.Domain.Common;

namespace Booking.Domain.Guests;

/// <summary>
/// F-62 (B-17, ADR 0015): the guest's personal data was anonymised. Ids, a time and a role only, never personal data;
/// stream <c>guest-{id}</c> in the event store, <c>guest-erased.v1</c> on the bus.
/// </summary>
public sealed record GuestErased(Guid GuestId, DateTimeOffset OccurredAt, string RequestedByRole) : IDomainEvent;

/// <summary>Stream id of a guest's events (<c>guest-erased.v1.schema.json</c>).</summary>
public static class GuestEvents
{
    public static string StreamId(Guid guestId) => $"guest-{guestId}";
}
