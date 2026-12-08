namespace Loyalty.Api.Domain;

/// <summary>The balances a member's bookings and manual adjustments add up to on a given hotel day.</summary>
/// <param name="Posted">Points of stays that ended, plus manual adjustments: the balance the tier is based on.</param>
/// <param name="Pending">Points of stays that have not ended yet.</param>
/// <param name="NextPostingOn">The earliest day pending points post on, or null when nothing is pending.</param>
public sealed record Balances(int Posted, int Pending, DateOnly? NextPostingOn)
{
    public static Balances Compute(IEnumerable<BookingAccrual> accruals, int manualPoints, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(accruals);
        // Summed as long: one booking may earn up to 100,000,000 points.
        long posted = manualPoints;
        long pending = 0;
        DateOnly? next = null;
        foreach (var accrual in accruals.Where(a => a.Points > 0))
        {
            if (accrual.CheckOut <= today)
            {
                posted += accrual.Points;
            }
            else
            {
                pending += accrual.Points;
                next = next is { } day && day <= accrual.CheckOut ? day : accrual.CheckOut;
            }
        }

        return new Balances(Clamp(posted), Clamp(pending), next);
    }

    private static int Clamp(long points) => (int)Math.Clamp(points, int.MinValue, int.MaxValue);
}

/// <summary>A tier change to publish as <c>LoyaltyTierChanged</c>.</summary>
public sealed record TierChange(Guid GuestId, string? PreviousTier, string? Tier, int PointsBalance, int StreamVersion, DateTimeOffset EffectiveAt);

/// <summary>
/// A loyalty member (<c>Members</c>): one row per guest who earned or was given points. Holds the balances and the
/// tier the ledger adds up to, kept current by every ledger write and by the daily posting of ended stays. The tier
/// follows the posted balance only, so it moves when a stay ends, a booking is cancelled or an Admin adjusts.
/// <see cref="StreamVersion"/> numbers the member's <c>LoyaltyTierChanged</c> events (stream <c>member-{guestId}</c>).
/// </summary>
public sealed class Member
{
    private Member()
    {
    }

    public Member(Guid guestId, DateTimeOffset now)
    {
        GuestId = guestId;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid GuestId { get; private set; }

    public string? Tier { get; private set; }

    /// <summary>Posted points; can drop below zero only when a reversal follows a manual debit (shown as 0).</summary>
    public int PointsBalance { get; private set; }

    public int PendingPoints { get; private set; }

    /// <summary>The posting job looks at members whose next pending stay ends on or before today.</summary>
    public DateOnly? NextPostingOn { get; private set; }

    public int StreamVersion { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>F-62 / ADR 0015: set by <c>GuestErased</c>. The ledger totals stay (pseudonymous); nothing accrues any more.</summary>
    public DateTimeOffset? ErasedAt { get; private set; }

    public bool Erased => ErasedAt is not null;

    /// <summary>Takes the new balances and tier; returns the tier change to publish, or null when the tier stayed.</summary>
    public TierChange? Update(Balances balances, IReadOnlyList<TierRule> rules, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(balances);
        if (Erased)
        {
            throw new InvalidOperationException("An erased member does not change.");
        }

        PointsBalance = balances.Posted;
        PendingPoints = balances.Pending;
        NextPostingOn = balances.NextPostingOn;
        UpdatedAt = now;
        var tier = Tiers.For(balances.Posted, rules)?.Tier;
        if (tier == Tier)
        {
            return null;
        }

        var previous = Tier;
        Tier = tier;
        StreamVersion++;
        return new TierChange(GuestId, previous, tier, Math.Max(0, balances.Posted), StreamVersion, now);
    }

    /// <summary>Pseudonymises the member: no tier, nothing pending, no further accrual. Balances stay as totals.</summary>
    public bool Erase(DateTimeOffset erasedAt)
    {
        if (Erased)
        {
            return false;
        }

        ErasedAt = erasedAt;
        Tier = null;
        PendingPoints = 0;
        NextPostingOn = null;
        UpdatedAt = erasedAt;
        return true;
    }
}
