using Loyalty.Api.Domain;

namespace Loyalty.UnitTests;

public class MemberTests
{
    private static readonly DateOnly Today = new(2027, 3, 4);

    private static BookingAccrual Accrual(int points, string checkOut, bool cancelled = false)
    {
        var accrual = new BookingAccrual(Guid.CreateVersion7(), Samples.GuestId);
        accrual.Apply(new BookingPointsChange(Guid.CreateVersion7(), LedgerKinds.Earn, accrual.BookingId, Samples.GuestId, 1,
            DateOnly.Parse(checkOut, null), points, cancelled, 1, Samples.At), Samples.At);
        return accrual;
    }

    [Fact]
    public void Points_post_on_the_check_out_day_and_are_pending_before()
    {
        var balances = Balances.Compute(
            [Accrual(1000, "2027-03-04"), Accrual(2000, "2027-03-01"), Accrual(3000, "2027-03-10"), Accrual(4000, "2027-03-06")],
            manualPoints: 500, Today);

        balances.ShouldBe(new Balances(Posted: 3500, Pending: 7000, NextPostingOn: new DateOnly(2027, 3, 6)));
    }

    [Fact]
    public void Cancelled_bookings_count_for_nothing()
    {
        var balances = Balances.Compute([Accrual(1000, "2027-03-10", cancelled: true)], manualPoints: 0, Today);

        balances.ShouldBe(new Balances(0, 0, null));
    }

    [Fact]
    public void A_promotion_is_a_tier_change_with_the_next_stream_version()
    {
        var member = new Member(Samples.GuestId, Samples.At);

        var change = member.Update(new Balances(5000, 0, null), Tiers.Defaults, Samples.At);

        change.ShouldBe(new TierChange(Samples.GuestId, null, Tiers.Silver, 5000, 1, Samples.At));
        member.Tier.ShouldBe(Tiers.Silver);
        member.StreamVersion.ShouldBe(1);
    }

    [Fact]
    public void Balances_that_keep_the_tier_publish_nothing()
    {
        var member = new Member(Samples.GuestId, Samples.At);
        member.Update(new Balances(5000, 0, null), Tiers.Defaults, Samples.At);

        member.Update(new Balances(9000, 300, new DateOnly(2027, 4, 1)), Tiers.Defaults, Samples.At).ShouldBeNull();

        member.PointsBalance.ShouldBe(9000);
        member.PendingPoints.ShouldBe(300);
        member.NextPostingOn.ShouldBe(new DateOnly(2027, 4, 1));
        member.StreamVersion.ShouldBe(1);
    }

    [Fact]
    public void A_demotion_is_published_too_with_the_balance_never_below_zero()
    {
        var member = new Member(Samples.GuestId, Samples.At);
        member.Update(new Balances(10_000, 0, null), Tiers.Defaults, Samples.At);

        var change = member.Update(new Balances(-200, 0, null), Tiers.Defaults, Samples.At);

        change.ShouldBe(new TierChange(Samples.GuestId, Tiers.Gold, null, 0, 2, Samples.At));
    }

    [Fact]
    public void An_erased_member_loses_the_tier_and_never_changes_again()
    {
        var member = new Member(Samples.GuestId, Samples.At);
        member.Update(new Balances(10_000, 500, new DateOnly(2027, 4, 1)), Tiers.Defaults, Samples.At);

        member.Erase(Samples.At).ShouldBeTrue();
        member.Erase(Samples.At).ShouldBeFalse();

        member.Erased.ShouldBeTrue();
        member.Tier.ShouldBeNull();
        member.PendingPoints.ShouldBe(0);
        member.NextPostingOn.ShouldBeNull();
        Should.Throw<InvalidOperationException>(() => member.Update(new Balances(0, 0, null), Tiers.Defaults, Samples.At));
    }
}
