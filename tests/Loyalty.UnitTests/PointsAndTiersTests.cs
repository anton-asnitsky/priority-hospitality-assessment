using Loyalty.Api.Domain;

namespace Loyalty.UnitTests;

public class PointsAndTiersTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.09, 0)]
    [InlineData(0.1, 1)]
    [InlineData(100, 1000)]
    [InlineData(450.55, 4505)]
    [InlineData(10_000_000, 100_000_000)]
    public void Ten_points_per_currency_unit_rounded_down(decimal total, int points)
    {
        Points.ForAmount(total).ShouldBe(points);
    }

    [Fact]
    public void A_negative_amount_is_rejected()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Points.ForAmount(-1m));
    }

    [Fact]
    public void One_booking_never_earns_more_than_the_cap()
    {
        Points.ForAmount(decimal.MaxValue / 100).ShouldBe(Points.MaxPerBooking);
    }

    [Theory]
    [InlineData(-10, null)]
    [InlineData(0, null)]
    [InlineData(4_999, null)]
    [InlineData(5_000, Tiers.Silver)]
    [InlineData(9_999, Tiers.Silver)]
    [InlineData(10_000, Tiers.Gold)]
    [InlineData(24_999, Tiers.Gold)]
    [InlineData(25_000, Tiers.Platinum)]
    [InlineData(1_000_000, Tiers.Platinum)]
    public void The_tier_is_the_highest_one_the_posted_balance_reaches(int balance, string? tier)
    {
        (Tiers.For(balance, Tiers.Defaults)?.Tier).ShouldBe(tier);
    }

    [Fact]
    public void The_next_tier_climbs_one_rank_and_stops_at_the_top()
    {
        Tiers.Next(null, Tiers.Defaults)!.Tier.ShouldBe(Tiers.Silver);
        Tiers.Next(Tiers.For(5_000, Tiers.Defaults), Tiers.Defaults)!.Tier.ShouldBe(Tiers.Gold);
        Tiers.Next(Tiers.For(10_000, Tiers.Defaults), Tiers.Defaults)!.Tier.ShouldBe(Tiers.Platinum);
        Tiers.Next(Tiers.For(25_000, Tiers.Defaults), Tiers.Defaults).ShouldBeNull();
    }

    [Fact]
    public void Default_benefits_grow_with_the_tier()
    {
        Tiers.Defaults.Select(t => t.DiscountPercent).ShouldBe([2m, 5m, 10m]);
        Tiers.Defaults.Select(t => t.LateCheckout).ShouldBe([false, true, true]);
        Tiers.Defaults.Select(t => t.Rank).ShouldBe([1, 2, 3]);
    }
}
