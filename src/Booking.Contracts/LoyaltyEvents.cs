namespace Booking.Contracts;

/// <summary>
/// F-71: exchange, routing key and event name of loyalty-api (<c>docs/api/asyncapi.yaml</c>, ADR 0006). Kept with the
/// booking contracts so consumers (notification-worker, later pricing-api) read it without referencing loyalty-api.
/// </summary>
public static class LoyaltyEvents
{
    public const string Exchange = "loyalty.events";
    public const string Producer = "loyalty";

    public const string TierChanged = "LoyaltyTierChanged";
    public const string TierChangedRoutingKey = "loyalty-tier-changed.v1";

    public const string StreamPrefix = "member-";

    public static string StreamId(Guid guestId) => $"{StreamPrefix}{guestId}";
}

/// <summary>
/// <c>loyalty-tier-changed.v1</c> data (<c>loyalty-tier-changed.v1.schema.json</c>): ids, tiers and a balance, no
/// personal data. A null tier means none; consumers treat an unknown tier as no benefit.
/// </summary>
public sealed record LoyaltyTierChangedV1(Guid GuestId, string? PreviousTier, string? Tier, int PointsBalance, DateTimeOffset EffectiveAt);
