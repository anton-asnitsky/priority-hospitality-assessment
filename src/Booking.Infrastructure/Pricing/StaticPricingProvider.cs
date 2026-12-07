using Booking.Application.Pricing;
using Booking.Domain.Bookings;
using Booking.Domain.Rooms;

namespace Booking.Infrastructure.Pricing;

/// <summary>M1 pricing: a flat $100 per night for every room type (A-02); replaced by the Pricing service in M5 (F-53).</summary>
public sealed class StaticPricingProvider : IPricingProvider
{
    public const decimal NightlyRate = 100.00m;
    public const string Currency = "USD";

    public Task<PriceQuote> QuoteAsync(RoomType roomType, StayPeriod stay, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stay);
        return Task.FromResult(new PriceQuote(NightlyRate, NightlyRate * stay.Nights, Currency));
    }
}
