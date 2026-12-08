using System.Text;
using System.Text.Json;
using Pricing.Api.Application;
using Pricing.Api.Domain;

namespace Pricing.UnitTests;

/// <summary>F-71: the <c>MemberTiers</c> projection and the events that feed it.</summary>
public class MemberTierTests
{
    private static readonly Guid GuestId = Guid.Parse("0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3");
    private static readonly DateTimeOffset Now = new(2027, 1, 16, 0, 5, 0, TimeSpan.Zero);

    [Fact]
    public void A_newer_tier_replaces_the_stored_one_and_a_stale_or_repeated_one_does_not()
    {
        var member = MemberTier.Create(GuestId, "Silver", 2, Now);

        member.Apply("Gold", 4, Now).ShouldBeTrue();
        member.Apply("Silver", 3, Now).ShouldBeFalse();
        member.Apply("Silver", 4, Now).ShouldBeFalse();

        member.Tier.ShouldBe("Gold");
        member.StreamVersion.ShouldBe(4);
    }

    [Fact]
    public void An_unknown_tier_is_kept_as_no_tier()
    {
        MemberTier.Create(GuestId, "Diamond", 1, Now).Tier.ShouldBeNull();
        var member = MemberTier.Create(GuestId, "Gold", 1, Now);
        member.Apply("Diamond", 2, Now).ShouldBeTrue();
        member.Tier.ShouldBeNull();
    }

    [Fact]
    public void Erasure_forgets_the_tier_for_good()
    {
        var member = MemberTier.Create(GuestId, "Platinum", 5, Now);

        member.Erase(Now).ShouldBeTrue();
        member.Erase(Now).ShouldBeFalse();
        member.Apply("Gold", 6, Now).ShouldBeFalse();

        member.Tier.ShouldBeNull();
        member.Erased.ShouldBeTrue();
    }

    [Fact]
    public void A_tombstone_for_a_guest_without_a_row_blocks_later_tier_changes()
    {
        var member = MemberTier.ErasedMember(GuestId, Now);

        member.Apply("Gold", 1, Now).ShouldBeFalse();
        member.Tier.ShouldBeNull();
        member.StreamVersion.ShouldBe(0);
    }

    [Fact]
    public void A_tier_change_is_read_from_loyalty_events()
    {
        var read = MemberEventReader.Read(TierChanged(GuestId, "Gold", version: 4), "LoyaltyTierChanged");

        read.ShouldBe(new MemberTierChanged(new TierChange(GuestId, "Gold", 4)));
    }

    [Fact]
    public void A_demotion_to_no_tier_is_read_as_null()
    {
        MemberEventReader.Read(TierChanged(GuestId, null, version: 7), "LoyaltyTierChanged").ShouldBe(new MemberTierChanged(new TierChange(GuestId, null, 7)));
    }

    [Fact]
    public void A_guest_erasure_is_read_from_booking_events()
    {
        MemberEventReader.Read(Erased(GuestId), "GuestErased").ShouldBe(new MemberErased(GuestId));
    }

    [Theory]
    [InlineData("other-stream")]
    [InlineData("member-0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d")]
    public void A_tier_change_on_another_members_stream_is_refused(string streamId)
    {
        var error = Should.Throw<UnprocessableEventException>(() => MemberEventReader.Read(TierChanged(GuestId, "Gold", 1, streamId: streamId), "LoyaltyTierChanged"));

        error.Reason.ShouldBe("schema_invalid");
    }

    [Theory]
    [InlineData("booking", "LoyaltyTierChanged", "unknown_event_type")]
    [InlineData("loyalty", "GuestErased", "unknown_event_type")]
    [InlineData("loyalty", "BookingCreated", "unknown_event_type")]
    public void Events_from_the_wrong_producer_are_refused(string producer, string eventType, string reason)
    {
        var body = Envelope(eventType, producer, LoyaltyStream(GuestId), 1, new { guestId = GuestId });

        Should.Throw<UnprocessableEventException>(() => MemberEventReader.Read(body, eventType)).Reason.ShouldBe(reason);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"LoyaltyTierChanged","version":2,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"loyalty","streamId":"member-0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3","streamVersion":1,"data":{}}""")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"LoyaltyTierChanged","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"loyalty","streamId":"member-0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3","streamVersion":1,"data":"Gold"}""")]
    public void Malformed_member_events_are_schema_invalid(string json)
    {
        Should.Throw<UnprocessableEventException>(() => MemberEventReader.Read(Encoding.UTF8.GetBytes(json), "LoyaltyTierChanged")).Reason.ShouldBe("schema_invalid");
    }

    [Fact]
    public void Each_queue_takes_only_its_own_event_type()
    {
        // A tier change on the erasure queue (bound to booking.events) or an erasure on the tier queue is refused.
        Should.Throw<UnprocessableEventException>(() => MemberEventReader.Read(TierChanged(GuestId, "Gold", 1), "GuestErased"))
            .Reason.ShouldBe("unknown_event_type");
        Should.Throw<UnprocessableEventException>(() => MemberEventReader.Read(Erased(GuestId), "LoyaltyTierChanged"))
            .Reason.ShouldBe("unknown_event_type");
        Pricing.Api.Infrastructure.Messaging.PricingTopology.MemberEventType("pricing.loyalty-tier-changed.v1").ShouldBe("LoyaltyTierChanged");
        Pricing.Api.Infrastructure.Messaging.PricingTopology.MemberEventType("pricing.guest-erased.v1").ShouldBe("GuestErased");
        Pricing.Api.Infrastructure.Messaging.PricingTopology.MemberEventType("pricing.booking-created.v1").ShouldBeNull();
    }

    private static string LoyaltyStream(Guid guestId) => $"member-{guestId}";

    private static byte[] TierChanged(Guid guestId, string? tier, int version, string? streamId = null) =>
        Envelope("LoyaltyTierChanged", "loyalty", streamId ?? LoyaltyStream(guestId), version, new
        {
            guestId,
            previousTier = "Silver",
            tier,
            pointsBalance = 10_250,
            effectiveAt = "2027-01-16T00:05:00Z",
        });

    private static byte[] Erased(Guid guestId) =>
        Envelope("GuestErased", "booking", $"guest-{guestId}", 1, new
        {
            guestId,
            erasedAt = "2027-01-16T00:05:00Z",
            requestedByRole = "Admin",
            legalHoldRetained = Array.Empty<string>(),
        });

    private static byte[] Envelope(string eventType, string producer, string streamId, int version, object data) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            eventId = Guid.CreateVersion7(),
            eventType,
            version = 1,
            occurredAt = "2027-01-16T00:05:00Z",
            correlationId = "c",
            causationId = (string?)null,
            producer,
            streamId,
            streamVersion = version,
            data,
        });
}
