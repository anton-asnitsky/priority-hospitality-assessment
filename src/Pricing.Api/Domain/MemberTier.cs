namespace Pricing.Api.Domain;

/// <summary>
/// Projection of one loyalty member's tier (services.md 6.2, ADR 0008): fed by <c>LoyaltyTierChanged</c>, read by the
/// tier rule. Holds the guest id (a random public id) and the tier, nothing else. <see cref="StreamVersion"/> is the
/// version in the member's stream (<c>member-{guestId}</c>), so a stale or repeated event never overwrites a newer
/// tier. <c>GuestErased</c> turns the row into a tombstone (<see cref="Erased"/>, no tier) that later tier events cannot
/// revive, because loyalty's outbox may still relay a change that was written before the erasure.
/// </summary>
public sealed class MemberTier
{
    private MemberTier()
    {
    }

    private MemberTier(Guid guestId, string? tier, int streamVersion, bool erased, DateTimeOffset updatedAt)
    {
        GuestId = guestId;
        Tier = tier;
        StreamVersion = streamVersion;
        Erased = erased;
        UpdatedAt = updatedAt;
    }

    public Guid GuestId { get; private set; }

    /// <summary>One of <see cref="LoyaltyTiers.All"/>, or null for no tier (or an unknown one: no benefit).</summary>
    public string? Tier { get; private set; }

    public int StreamVersion { get; private set; }

    public bool Erased { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static MemberTier Create(Guid guestId, string? tier, int streamVersion, DateTimeOffset updatedAt) =>
        new(guestId, LoyaltyTiers.Known(tier), streamVersion, erased: false, updatedAt);

    /// <summary>The tombstone for a guest pricing had no row for yet.</summary>
    public static MemberTier ErasedMember(Guid guestId, DateTimeOffset updatedAt) =>
        new(guestId, tier: null, streamVersion: 0, erased: true, updatedAt);

    /// <summary>Takes the event's tier if it is newer than what is stored; false for a stale or repeated event or an erased member.</summary>
    public bool Apply(string? tier, int streamVersion, DateTimeOffset updatedAt)
    {
        if (Erased || streamVersion <= StreamVersion)
        {
            return false;
        }

        Tier = LoyaltyTiers.Known(tier);
        StreamVersion = streamVersion;
        UpdatedAt = updatedAt;
        return true;
    }

    /// <summary>Forgets the tier for good; false when already erased.</summary>
    public bool Erase(DateTimeOffset updatedAt)
    {
        if (Erased)
        {
            return false;
        }

        Tier = null;
        Erased = true;
        UpdatedAt = updatedAt;
        return true;
    }
}

/// <summary>The tiers of <c>loyalty-tier-changed.v1</c>. Any other value means no benefit (the schema allows new tiers).</summary>
public static class LoyaltyTiers
{
    public static readonly IReadOnlyList<string> All = ["Silver", "Gold", "Platinum"];

    public static string? Known(string? tier) => All.FirstOrDefault(t => string.Equals(t, tier, StringComparison.Ordinal));
}
