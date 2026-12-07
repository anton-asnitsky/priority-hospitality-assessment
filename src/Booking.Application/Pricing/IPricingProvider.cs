using Booking.Domain.Bookings;
using Booking.Domain.Rooms;

namespace Booking.Application.Pricing;

/// <summary>Price of a stay (ADR 0008): a static rate in M1 (A-02), the Pricing service from M5 (F-53).</summary>
public interface IPricingProvider
{
    Task<PriceQuote> QuoteAsync(RoomType roomType, StayPeriod stay, CancellationToken cancellationToken);
}

/// <summary>Average nightly rate and total for a stay, in <see cref="Currency"/> (ISO 4217).</summary>
public sealed record PriceQuote(decimal NightlyRate, decimal Total, string Currency);
