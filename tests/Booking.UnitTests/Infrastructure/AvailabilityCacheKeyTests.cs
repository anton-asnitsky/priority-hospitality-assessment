using Booking.Domain.Bookings;
using Booking.Infrastructure.Caching;

namespace Booking.UnitTests.Infrastructure;

/// <summary>F-51 (ADR 0013): cache keys, month scopes and the Redis circuit.</summary>
public class AvailabilityCacheKeyTests
{
    [Theory]
    [InlineData("2027-01-10", "2027-01-12", new[] { "2027-01" })]
    [InlineData("2027-01-30", "2027-02-01", new[] { "2027-01" })]
    [InlineData("2027-01-31", "2027-02-02", new[] { "2027-01", "2027-02" })]
    [InlineData("2027-12-20", "2028-01-05", new[] { "2027-12", "2028-01" })]
    public void A_stay_touches_the_months_of_its_nights(string checkIn, string checkOut, string[] months) =>
        AvailabilityCache.Months(Stay(checkIn, checkOut)).Select(m => m.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(months);

    [Fact]
    public void Keys_are_built_from_the_validated_stay_and_change_with_any_month_token()
    {
        var stay = Stay("2027-01-31", "2027-02-02");

        var key = AvailabilityCache.EntryKey(1, stay, AvailabilityCache.NoFilters, ["a1", "b1"]);

        key.ShouldStartWith($"avail:v1:h1:20270131:20270202:{AvailabilityCache.NoFilters}:g");
        AvailabilityCache.NoFilters.Length.ShouldBe(16);
        AvailabilityCache.EntryKey(1, stay, AvailabilityCache.NoFilters, ["a1", "b1"]).ShouldBe(key);
        AvailabilityCache.EntryKey(1, stay, AvailabilityCache.NoFilters, ["a1", "b2"]).ShouldNotBe(key);
        AvailabilityCache.EntryKey(2, stay, AvailabilityCache.NoFilters, ["a1", "b1"]).ShouldNotBe(key);
        AvailabilityCache.GenerationKey(1, new DateOnly(2027, 2, 1)).ShouldBe("avail:v1:h1:gen:m2027-02");
    }

    [Fact]
    public void The_circuit_opens_after_five_failures_and_then_lets_one_probe_through()
    {
        var time = new ManualTime();
        var circuit = new RedisCircuit(time);

        for (var i = 1; i < RedisCircuit.FailureThreshold; i++)
        {
            circuit.TryEnter().ShouldBeTrue();
            circuit.Failure().ShouldBeFalse();
        }

        circuit.Failure().ShouldBeTrue();
        circuit.IsOpen.ShouldBeTrue();
        circuit.TryEnter().ShouldBeFalse();

        time.Advance(RedisCircuit.OpenFor);
        circuit.TryEnter().ShouldBeTrue("the probe");
        circuit.TryEnter().ShouldBeFalse("only one probe at a time");
        circuit.IsOpen.ShouldBeTrue();
        circuit.Failure().ShouldBeTrue("a failed probe opens it again");
        circuit.TryEnter().ShouldBeFalse();

        time.Advance(RedisCircuit.OpenFor);
        circuit.TryEnter().ShouldBeTrue();
        circuit.Abandon();
        circuit.TryEnter().ShouldBeTrue("a cancelled probe hands over to the next caller");
        circuit.Success();
        circuit.IsOpen.ShouldBeFalse();
        circuit.TryEnter().ShouldBeTrue();
        circuit.TryEnter().ShouldBeTrue("closed: everyone uses Redis");
        circuit.Failure().ShouldBeFalse("a success reset the count");
    }

    private static StayPeriod Stay(string checkIn, string checkOut) =>
        StayPeriod.Create(DateOnly.Parse(checkIn, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(checkOut, System.Globalization.CultureInfo.InvariantCulture)).Value;

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
