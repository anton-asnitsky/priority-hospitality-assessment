using Booking.Domain.Bookings;
using Booking.Domain.Rooms;

namespace Booking.Application.Pricing;

/// <summary>
/// Price of a stay (ADR 0008): the static rate (A-02) by default, pricing-api with the static rate as fallback when it
/// is configured (F-53). Never fails for a valid stay: pricing must not make booking unavailable (D-05).
/// </summary>
public interface IPricingProvider
{
    Task<PriceQuote> QuoteAsync(int hotelId, RoomType roomType, StayPeriod stay, CancellationToken cancellationToken);
}

/// <summary>Average nightly rate and total for a stay, in <see cref="Currency"/> (ISO 4217), and where it came from.</summary>
public sealed record PriceQuote(decimal NightlyRate, decimal Total, string Currency, PriceSource Source);
