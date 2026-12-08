using Booking.Application.Pricing;
using Booking.Domain.Bookings;
using Booking.Domain.Rooms;

namespace Booking.Infrastructure.Pricing;

/// <summary>
/// A flat $100 per night for every room type (A-02): the provider when pricing-api is not configured, and the
/// fallback rate when it is (ADR 0008).
/// </summary>
public sealed class StaticPricingProvider : IPricingProvider
{
    public const decimal NightlyRate = 100.00m;
    public const string Currency = "USD";

    public static PriceQuote Quote(StayPeriod stay, PriceSource source)
    {
        ArgumentNullException.ThrowIfNull(stay);
        return new PriceQuote(NightlyRate, NightlyRate * stay.Nights, Currency, source);
    }

    public Task<PriceQuote> QuoteAsync(int hotelId, RoomType roomType, StayPeriod stay, Guid? guestId, CancellationToken cancellationToken) =>
        Task.FromResult(Quote(stay, PriceSource.Static));
}
