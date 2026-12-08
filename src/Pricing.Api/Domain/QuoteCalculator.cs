namespace Pricing.Api.Domain;

/// <summary>Booked and sellable rooms of one type on one night.</summary>
public readonly record struct Occupancy(int Booked, int Sellable)
{
    /// <summary>Booked share in percent; null when the type has no sellable room (inventory unknown or all closed).</summary>
    public decimal? Percent => Sellable > 0 ? Booked * 100m / Sellable : null;
}

public sealed record NightlyRate(DateOnly Date, decimal Rate, IReadOnlyList<string> AppliedRules);

public sealed record Quote(
    int HotelId,
    string RoomType,
    DateOnly CheckIn,
    DateOnly CheckOut,
    string Currency,
    IReadOnlyList<NightlyRate> Nights,
    decimal Total);

/// <summary>
/// The pricing rules (ADR 0008): every night starts at the base rate; each enabled season covering the night and the
/// occupancy rule (booked share strictly above the threshold) and the member's tier (F-71) add their percentages, which
/// are summed, never compounded, so the order of rules does not matter. Rates are rounded to cents (away from zero) per night, and the
/// total is the sum of the rounded nights, so the breakdown always adds up.
/// </summary>
public static class QuoteCalculator
{
    public static Quote Calculate(
        int hotelId, string roomType, DateOnly checkIn, DateOnly checkOut, PricingOptions options, Func<DateOnly, Occupancy> occupancy,
        string? memberTier = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(occupancy);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(checkOut, checkIn);

        var tierPercent = options.Loyalty.PercentFor(memberTier);
        var nights = new List<NightlyRate>();
        for (var night = checkIn; night < checkOut; night = night.AddDays(1))
        {
            var rules = new List<string>();
            var percent = 0m;
            foreach (var season in options.Seasons.Where(s => s.Enabled && s.Covers(night)))
            {
                rules.Add($"season:{season.Name}");
                percent += season.Percent;
            }

            if (options.Occupancy.Enabled && occupancy(night).Percent is { } booked && booked > options.Occupancy.ThresholdPercent)
            {
                rules.Add(OccupancyRule.Name);
                percent += options.Occupancy.Percent;
            }

            if (tierPercent is { } discount)
            {
                rules.Add($"{LoyaltyRule.Prefix}{memberTier}");
                percent += discount;
            }

            // Never free: a stack of discounts stops at 10 % of the base rate.
            var factor = Math.Max(0.1m, 1m + (percent / 100m));
            nights.Add(new NightlyRate(night, Math.Round(options.BaseRate * factor, 2, MidpointRounding.AwayFromZero), rules));
        }

        return new Quote(hotelId, roomType, checkIn, checkOut, options.Currency, nights, nights.Sum(n => n.Rate));
    }
}
