using Booking.Domain.Bookings;

namespace Booking.Application.Rooms;

/// <summary>
/// F-51 (B-03, ADR 0013): cache-aside for the anonymous availability result. Only the search reads it; booking
/// writes never do, so a stale entry can cost one 409, never a double booking (ADR 0005).
/// </summary>
public interface IAvailabilityCache
{
    /// <summary>The cached result for the stay, or <paramref name="factory"/>'s result (then cached).</summary>
    ValueTask<AvailabilityResult> GetOrCreateAsync(
        int hotelId,
        StayPeriod stay,
        Func<CancellationToken, ValueTask<AvailabilityResult>> factory,
        CancellationToken cancellationToken);

    /// <summary>
    /// Called after a booking change commits, with the old and the new stay: every cached search that touches one
    /// of their months is dropped. Never throws; a failed invalidation is logged and bounded by the TTL.
    /// </summary>
    Task InvalidateAsync(int hotelId, IReadOnlyCollection<StayPeriod> stays, CancellationToken cancellationToken);
}
