using System.Globalization;

namespace Pricing.Api.Domain;

/// <summary>
/// <c>Pricing:*</c>: the rate card. Rules are static configuration until an admin UI exists (events README). With no rule
/// enabled every night costs <see cref="BaseRate"/> (A-02), so switching the service on changes nothing (ADR 0008).
/// </summary>
public sealed class PricingOptions
{
    public const string SectionName = "Pricing";

    /// <summary>A-02: $100 per night.</summary>
    public decimal BaseRate { get; set; } = 100m;

    /// <summary>ISO 4217; the whole platform prices in one currency.</summary>
    public string Currency { get; set; } = "USD";

    /// <summary>Longest stay that can be quoted (same limit as booking-api).</summary>
    public int MaxNights { get; set; } = 30;

    public IList<SeasonRule> Seasons { get; } = [];

    public OccupancyRule Occupancy { get; set; } = new();

    public LoyaltyRule Loyalty { get; set; } = new();

    /// <summary>Configuration problems, empty when the rate card is usable.</summary>
    public IEnumerable<string> Validate()
    {
        if (BaseRate is <= 0 or > 10_000)
        {
            yield return "Pricing:BaseRate must be greater than 0 and at most 10000.";
        }

        if (Currency is not { Length: 3 } || !Currency.All(char.IsAsciiLetterUpper))
        {
            yield return "Pricing:Currency must be an ISO 4217 code such as USD.";
        }

        if (MaxNights is < 1 or > 365)
        {
            yield return "Pricing:MaxNights must be 1..365.";
        }

        foreach (var season in Seasons)
        {
            if (string.IsNullOrWhiteSpace(season.Name) || season.Name.Length > 32)
            {
                yield return "Pricing:Seasons:*:Name must be 1..32 characters.";
            }

            if (!SeasonRule.TryParseMonthDay(season.Start, out _) || !SeasonRule.TryParseMonthDay(season.End, out _))
            {
                yield return $"Pricing:Seasons '{season.Name}': Start and End must be MM-dd, e.g. 07-01.";
            }

            if (season.Percent is < -90 or > 300)
            {
                yield return $"Pricing:Seasons '{season.Name}': Percent must be -90..300.";
            }
        }

        if (Occupancy.ThresholdPercent is < 0 or >= 100 || Occupancy.Percent is < -90 or > 300)
        {
            yield return "Pricing:Occupancy: ThresholdPercent must be 0..99 and Percent -90..300.";
        }

        if (Loyalty.Tiers.Keys.Any(tier => LoyaltyTiers.Known(tier) is null))
        {
            yield return "Pricing:Loyalty:Tiers may only name Silver, Gold and Platinum.";
        }

        if (Loyalty.Tiers.Values.Any(percent => percent is < -90 or > 0))
        {
            yield return "Pricing:Loyalty:Tiers: each Percent must be -90..0 (a discount).";
        }
    }
}

/// <summary>
/// A yearly date range (inclusive, may wrap the new year, e.g. 12-20 to 01-05) that changes the nightly rate by
/// <see cref="Percent"/>. Off unless <see cref="Enabled"/>.
/// </summary>
public sealed class SeasonRule
{
    public string Name { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    /// <summary>First night, <c>MM-dd</c>.</summary>
    public string Start { get; set; } = string.Empty;

    /// <summary>Last night, <c>MM-dd</c>.</summary>
    public string End { get; set; } = string.Empty;

    public decimal Percent { get; set; }

    public bool Covers(DateOnly night)
    {
        if (!TryParseMonthDay(Start, out var start) || !TryParseMonthDay(End, out var end))
        {
            return false;
        }

        var day = (night.Month * 100) + night.Day;
        return start <= end ? day >= start && day <= end : day >= start || day <= end;
    }

    /// <summary><c>MM-dd</c> as <c>month * 100 + day</c>; 02-29 is allowed (it only matches in leap years).</summary>
    public static bool TryParseMonthDay(string? value, out int monthDay)
    {
        monthDay = 0;
        if (value is not { Length: 5 } || value[2] != '-'
            || !int.TryParse(value.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            || !int.TryParse(value.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var day)
            || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(2024, month))
        {
            return false;
        }

        monthDay = (month * 100) + day;
        return true;
    }
}

/// <summary>
/// Surcharge (or discount) when more than <see cref="ThresholdPercent"/> of the sellable rooms of the type are booked
/// that night, e.g. +20 % above 80 % (F-53). Off unless <see cref="Enabled"/>.
/// </summary>
public sealed class OccupancyRule
{
    public const string Name = "occupancy";

    public bool Enabled { get; set; }

    public decimal ThresholdPercent { get; set; } = 80;

    public decimal Percent { get; set; } = 20;
}

/// <summary>
/// The member discount (F-71, ADR 0008): a guest's tier from the <see cref="MemberTier"/> projection adds its percentage,
/// e.g. Gold -5 %. Applied only when the quote names a guest and the caller may ask for that guest (services.md 6.2).
/// The defaults are loyalty-api's benefits (<c>GET /api/loyalty/tiers</c>); Pricing owns the rate card, so a change of
/// benefit is made in both places. Off unless <see cref="Enabled"/>.
/// </summary>
public sealed class LoyaltyRule
{
    public const string Prefix = "loyalty:";

    public bool Enabled { get; set; }

    /// <summary>Tier -> percent (negative = discount). A tier missing here gets nothing.</summary>
    public Dictionary<string, decimal> Tiers { get; } = new(StringComparer.Ordinal)
    {
        ["Silver"] = -2,
        ["Gold"] = -5,
        ["Platinum"] = -10,
    };

    /// <summary>The percentage for <paramref name="tier"/>, or null when the rule is off or the tier earns nothing.</summary>
    public decimal? PercentFor(string? tier) =>
        Enabled && tier is not null && Tiers.TryGetValue(tier, out var percent) && percent != 0 ? percent : null;
}
