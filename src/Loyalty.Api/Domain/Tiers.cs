namespace Loyalty.Api.Domain;

/// <summary>
/// One tier and its benefits (services.md 6.5, table <c>TierRules</c>). A member holds the highest tier whose
/// <see cref="MinPoints"/> their posted balance reaches; below the lowest tier they hold none (null).
/// </summary>
public sealed class TierRule
{
    private TierRule()
    {
        Tier = string.Empty;
    }

    public TierRule(string tier, int rank, int minPoints, decimal discountPercent, bool lateCheckout)
    {
        Tier = tier;
        Rank = rank;
        MinPoints = minPoints;
        DiscountPercent = discountPercent;
        LateCheckout = lateCheckout;
    }

    public string Tier { get; private set; }

    /// <summary>1 = lowest. Orders the tiers; a promotion raises it, a demotion lowers it.</summary>
    public int Rank { get; private set; }

    /// <summary>Posted points needed to hold the tier.</summary>
    public int MinPoints { get; private set; }

    /// <summary>Discount on the nightly rate, applied by Pricing from <c>LoyaltyTierChanged</c> (ADR 0008).</summary>
    public decimal DiscountPercent { get; private set; }

    /// <summary>The front desk may grant a late checkout (a flag only: no check-out time logic in scope).</summary>
    public bool LateCheckout { get; private set; }
}

/// <summary>The tier names of <c>loyalty-tier-changed.v1</c> and the default rules seeded by the initial migration.</summary>
public static class Tiers
{
    public const string Silver = "Silver";
    public const string Gold = "Gold";
    public const string Platinum = "Platinum";

    /// <summary>
    /// 10 points per $1 means 1,000 points per night at the $100 base rate: Silver after 5 nights, Gold after 10,
    /// Platinum after 25.
    /// </summary>
    public static IReadOnlyList<TierRule> Defaults { get; } =
    [
        new(Silver, 1, 5_000, 2m, lateCheckout: false),
        new(Gold, 2, 10_000, 5m, lateCheckout: true),
        new(Platinum, 3, 25_000, 10m, lateCheckout: true),
    ];

    /// <summary>The highest tier <paramref name="points"/> reaches, or null below the lowest one.</summary>
    public static TierRule? For(int points, IReadOnlyList<TierRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.Where(r => points >= r.MinPoints).MaxBy(r => r.Rank);
    }

    /// <summary>The next tier above <paramref name="current"/> (the lowest one when there is none), or null at the top.</summary>
    public static TierRule? Next(TierRule? current, IReadOnlyList<TierRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var rank = current?.Rank ?? 0;
        return rules.Where(r => r.Rank > rank).MinBy(r => r.Rank);
    }
}

/// <summary>Points arithmetic (services.md 6.5): 10 points per whole $1 of the booking's <c>TotalAmount</c>.</summary>
public static class Points
{
    public const int PerCurrencyUnit = 10;

    /// <summary>The largest credit one booking can earn; the event schema caps the amount at 10,000,000.</summary>
    public const int MaxPerBooking = 100_000_000;

    public static int ForAmount(decimal totalAmount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(totalAmount);
        return (int)Math.Min(MaxPerBooking, Math.Floor(totalAmount * PerCurrencyUnit));
    }
}
