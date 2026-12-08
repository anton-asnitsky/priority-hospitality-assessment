using Analytics.Api.Domain;

namespace Analytics.Api.Application;

/// <summary>Writes <see cref="BookingFact"/> rows; idempotent by stream version.</summary>
public interface IBookingFactStore
{
    /// <returns>False when the event changed nothing (duplicate or stale).</returns>
    Task<bool> ApplyAsync(BookingChange change, CancellationToken cancellationToken);
}

/// <summary>The stays and room counts the reports are computed from.</summary>
public interface IAnalyticsReader
{
    /// <summary>Active (sellable) rooms of a hotel.</summary>
    Task<int> CountSellableRoomsAsync(int hotelId, CancellationToken cancellationToken);

    /// <summary>Stays of bookings that are not cancelled and hold at least one night in the range.</summary>
    Task<IReadOnlyList<StayRow>> ListActiveStaysAsync(int hotelId, DayRange range, CancellationToken cancellationToken);

    /// <summary>Booking and cancellation instants of the hotel inside [<paramref name="startUtc"/>, <paramref name="endUtc"/>).</summary>
    Task<IReadOnlyList<EventTimes>> ListEventTimesAsync(int hotelId, DateTimeOffset startUtc, DateTimeOffset endUtc, CancellationToken cancellationToken);
}

public sealed record StayRow(string RoomType, DateOnly CheckIn, DateOnly CheckOut, int Nights, decimal TotalAmount, string Currency);

public sealed record EventTimes(DateTimeOffset? BookedAt, DateTimeOffset? CancelledAt);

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
