using Booking.Application.Abstractions;
using Booking.Infrastructure;
using Booking.Infrastructure.Time;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.UnitTests.Infrastructure;

public class HotelClockTests
{
    // 22:30 UTC on 9 January is already 10 January in Jerusalem (UTC+2).
    private static readonly DateTimeOffset LateEveningUtc = new(2027, 1, 9, 22, 30, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Asia/Jerusalem", 10)]
    [InlineData("UTC", 9)]
    [InlineData("America/New_York", 9)]
    public void Today_is_the_date_in_the_hotels_time_zone(string zoneId, int expectedDay)
    {
        var clock = new HotelClock(new FrozenTimeProvider(LateEveningUtc), TimeZoneInfo.FindSystemTimeZoneById(zoneId));

        clock.Today.ShouldBe(new DateOnly(2027, 1, expectedDay));
        clock.UtcNow.ShouldBe(LateEveningUtc);
    }

    [Fact]
    public async Task F72_today_for_a_hotel_is_the_date_in_that_hotels_zone()
    {
        var zones = new Zones(new Dictionary<int, string> { [1] = "Asia/Jerusalem", [2] = "America/New_York" });
        var clock = new HotelClock(new FrozenTimeProvider(LateEveningUtc), TimeZoneInfo.FindSystemTimeZoneById("Asia/Jerusalem"), zones);

        (await clock.TodayForAsync(1, TestContext.Current.CancellationToken)).ShouldBe(new DateOnly(2027, 1, 10));
        (await clock.TodayForAsync(2, TestContext.Current.CancellationToken)).ShouldBe(new DateOnly(2027, 1, 9));
        // An unknown hotel falls back to the default zone; validation reports the hotel itself.
        (await clock.TodayForAsync(99, TestContext.Current.CancellationToken)).ShouldBe(clock.Today);
    }

    [Fact]
    public void Container_builds_the_clock_from_configuration()
    {
        using var provider = Provider(("Hotel:TimeZone", "Asia/Jerusalem"));

        provider.GetRequiredService<IHotelClock>().ShouldBeOfType<HotelClock>();
    }

    [Fact]
    public void Missing_time_zone_is_a_configuration_error()
    {
        using var provider = Provider();

        Should.Throw<InvalidOperationException>(provider.GetRequiredService<IHotelClock>).Message.ShouldContain("Hotel:TimeZone");
    }

    [Fact]
    public void Unknown_time_zone_is_a_configuration_error()
    {
        using var provider = Provider(("Hotel:TimeZone", "Mars/Olympus_Mons"));

        Should.Throw<TimeZoneNotFoundException>(provider.GetRequiredService<IHotelClock>);
    }

    private static ServiceProvider Provider(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value)))
            .Build();
        return new ServiceCollection().AddLogging().AddInfrastructure(configuration).BuildServiceProvider();
    }

    private sealed class Zones(IReadOnlyDictionary<int, string> zones) : IHotelTimeZones
    {
        public Task<TimeZoneInfo?> FindTimeZoneAsync(int hotelId, CancellationToken cancellationToken) =>
            Task.FromResult(zones.TryGetValue(hotelId, out var id) ? TimeZoneInfo.FindSystemTimeZoneById(id) : null);
    }

    private sealed class FrozenTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
