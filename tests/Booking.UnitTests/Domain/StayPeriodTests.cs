using Booking.Domain.Bookings;

namespace Booking.UnitTests.Domain;

public class StayPeriodTests
{
    private static readonly DateOnly Jan10 = new(2027, 1, 10);

    [Fact]
    public void Nights_are_the_days_between_checkin_and_checkout()
    {
        var stay = StayPeriod.Create(Jan10, Jan10.AddDays(3)).Value;

        stay.Nights.ShouldBe(3);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Checkout_must_be_after_checkin(int offsetDays)
    {
        var result = StayPeriod.Create(Jan10, Jan10.AddDays(offsetDays));

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(StayPeriod.InvalidDates);
    }

    [Theory]
    [InlineData(0, 3, 2, 5, true)]   // partial overlap
    [InlineData(0, 3, 1, 2, true)]   // contained
    [InlineData(0, 3, 3, 5, false)]  // checkout day is the next check-in (A-04)
    [InlineData(3, 5, 0, 3, false)]  // other way round
    [InlineData(0, 3, 5, 7, false)]  // disjoint
    public void Overlap_is_half_open(int aIn, int aOut, int bIn, int bOut, bool expected)
    {
        var a = StayPeriod.Create(Jan10.AddDays(aIn), Jan10.AddDays(aOut)).Value;
        var b = StayPeriod.Create(Jan10.AddDays(bIn), Jan10.AddDays(bOut)).Value;

        a.Overlaps(b).ShouldBe(expected);
        b.Overlaps(a).ShouldBe(expected);
    }
}
