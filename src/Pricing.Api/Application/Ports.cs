using Pricing.Api.Domain;

namespace Pricing.Api.Application;

/// <summary>Booked and sellable rooms of a type per night, from the local projections.</summary>
public interface IOccupancyReader
{
    Task<IReadOnlyDictionary<DateOnly, Occupancy>> ReadAsync(int hotelId, string roomType, DateOnly checkIn, DateOnly checkOut, CancellationToken cancellationToken);
}

/// <summary>A booking's state as one event describes it.</summary>
public sealed record StayChange(Guid BookingId, int HotelId, string RoomType, DateOnly CheckIn, DateOnly CheckOut, bool Cancelled, int StreamVersion);

/// <summary>Writes <see cref="BookedStay"/> rows; idempotent by stream version.</summary>
public interface IStayStore
{
    /// <returns>False when the event was stale or a duplicate.</returns>
    Task<bool> ApplyAsync(StayChange change, CancellationToken cancellationToken);
}

/// <summary>Room inventory from booking-api.</summary>
public interface IRoomInventorySource
{
    Task<IReadOnlyList<InventoryRoom>> ListAsync(CancellationToken cancellationToken);
}

public interface IInventoryStore
{
    /// <summary>Makes the stored inventory equal <paramref name="rooms"/> (insert, update, delete).</summary>
    Task ReplaceAsync(IReadOnlyList<InventoryRoom> rooms, CancellationToken cancellationToken);
}

/// <summary>A member's tier as one <c>LoyaltyTierChanged</c> describes it.</summary>
public sealed record TierChange(Guid GuestId, string? Tier, int StreamVersion);

/// <summary>The <see cref="MemberTier"/> projection.</summary>
public interface IMemberTierStore
{
    /// <returns>False when the event was stale or a duplicate, or the member is erased.</returns>
    Task<bool> ApplyAsync(TierChange change, CancellationToken cancellationToken);

    /// <summary>Forgets the guest's tier for good (<c>GuestErased</c>); false when already erased.</summary>
    Task<bool> EraseAsync(Guid guestId, CancellationToken cancellationToken);

    /// <summary>The guest's current tier, null for none, unknown or erased.</summary>
    Task<string?> FindTierAsync(Guid guestId, CancellationToken cancellationToken);
}
