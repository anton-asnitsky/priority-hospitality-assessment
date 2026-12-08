using Analytics.Api.Application;
using Analytics.Api.Domain;

namespace Analytics.UnitTests;

public class ReportTests
{
    private static readonly AnalyticsCaller Admin = new("Admin", []);
    private static readonly AnalyticsCaller Staff = new("Staff", []);
    private static readonly TimeZoneInfo Jerusalem = TimeZoneInfo.FindSystemTimeZoneById("Asia/Jerusalem");
    private static readonly DayRange March1To5 = new(new(2027, 3, 1), new(2027, 3, 5));

    private sealed class FakeReader : IAnalyticsReader
    {
        public int Sellable { get; init; } = 12;

        public List<StayRow> Stays { get; } = [];

        public List<EventTimes> Times { get; } = [];

        public Task<int> CountSellableRoomsAsync(int hotelId, CancellationToken cancellationToken) => Task.FromResult(Sellable);

        public Task<IReadOnlyList<StayRow>> ListActiveStaysAsync(int hotelId, DayRange range, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StayRow>>([.. Stays.Where(s => s.CheckIn <= range.To && s.CheckOut > range.From)]);

        public Task<IReadOnlyList<EventTimes>> ListEventTimesAsync(int hotelId, DateTimeOffset startUtc, DateTimeOffset endUtc, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EventTimes>>(Times);
    }

    [Fact]
    public async Task Occupancy_counts_each_night_a_stay_holds_inside_the_range()
    {
        var reader = new FakeReader { Sellable = 4 };
        reader.Stays.Add(new("Standard", new(2027, 2, 27), new(2027, 3, 2), 3, 300m, "USD")); // nights 27, 28, 1
        reader.Stays.Add(new("Suite", new(2027, 3, 1), new(2027, 3, 3), 2, 400m, "USD"));    // nights 1, 2
        reader.Stays.Add(new("Deluxe", new(2027, 3, 5), new(2027, 3, 9), 4, 400m, "USD"));   // night 5 in range

        var days = await new GetReports(reader, Jerusalem).OccupancyAsync(Admin, 1, March1To5, CancellationToken.None);

        days.Select(d => d.RoomsSold).ShouldBe([2, 1, 0, 0, 1]);
        days[0].Percent.ShouldBe(50m);
        days.ShouldAllBe(d => d.RoomsAvailable == 4);
    }

    [Fact]
    public async Task Occupancy_is_zero_percent_without_sellable_rooms()
    {
        var reader = new FakeReader { Sellable = 0 };
        reader.Stays.Add(new("Standard", new(2027, 3, 1), new(2027, 3, 2), 1, 100m, "USD"));

        var days = await new GetReports(reader, Jerusalem).OccupancyAsync(Admin, 1, March1To5, CancellationToken.None);

        days[0].Percent.ShouldBe(0m);
    }

    [Fact]
    public async Task Trend_counts_by_the_hotel_day_not_the_utc_day()
    {
        var reader = new FakeReader();
        // 23:30 UTC on 1 March is 01:30 on 2 March in Jerusalem (UTC+2).
        reader.Times.Add(new(new DateTimeOffset(2027, 3, 1, 23, 30, 0, TimeSpan.Zero), null));
        reader.Times.Add(new(new DateTimeOffset(2027, 3, 1, 10, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 3, 3, 10, 0, 0, TimeSpan.Zero)));
        // Before the range in hotel time (28 Feb 21:59 UTC = 23:59 local): not counted.
        reader.Times.Add(new(new DateTimeOffset(2027, 2, 28, 21, 59, 0, TimeSpan.Zero), null));

        var days = await new GetReports(reader, Jerusalem).TrendAsync(Admin, 1, March1To5, CancellationToken.None);

        days.Select(d => d.Created).ShouldBe([1, 1, 0, 0, 0]);
        days.Select(d => d.Cancelled).ShouldBe([0, 0, 1, 0, 0]);
    }

    [Fact]
    public async Task Revenue_spreads_each_total_over_its_nights_and_lists_every_room_type()
    {
        var reader = new FakeReader();
        reader.Stays.Add(new("Suite", new(2027, 2, 28), new(2027, 3, 2), 2, 500m, "USD"));    // 1 of 2 nights in range: 250
        reader.Stays.Add(new("Suite", new(2027, 3, 4), new(2027, 3, 7), 3, 1000m, "USD"));    // 2 of 3 nights: 666.67
        reader.Stays.Add(new("Standard", new(2027, 3, 1), new(2027, 3, 3), 2, 200m, "USD"));  // 2 nights: 200

        var lines = await new GetReports(reader, Jerusalem).RevenueAsync(Admin, 1, March1To5, CancellationToken.None);

        lines.ShouldBe(
        [
            new RevenueLine("Standard", "USD", 2, 200m),
            new RevenueLine("Deluxe", "USD", 0, 0m),
            new RevenueLine("Suite", "USD", 3, 916.67m),
        ]);
    }

    [Theory]
    [InlineData("2027-03-05", "2027-03-01", "range_invalid")]
    [InlineData("2027-01-01", "2028-01-02", "range_too_long")]
    public async Task Bad_ranges_are_refused(string from, string to, string code)
    {
        var range = new DayRange(DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture));

        var error = await Should.ThrowAsync<ReportValidationException>(() => new GetReports(new FakeReader(), Jerusalem).OccupancyAsync(Admin, 1, range, CancellationToken.None));

        error.Errors["to"].Code.ShouldBe(code);
    }

    [Fact]
    public async Task A_year_of_days_is_allowed()
    {
        var days = await new GetReports(new FakeReader(), Jerusalem).TrendAsync(Admin, 1, new(new(2028, 1, 1), new(2028, 12, 31)), CancellationToken.None);

        days.Count.ShouldBe(366);
    }

    [Fact]
    public async Task Staff_of_another_hotel_are_refused()
    {
        await Should.ThrowAsync<ReportForbiddenException>(() => new GetReports(new FakeReader(), Jerusalem).RevenueAsync(Staff, 2, March1To5, CancellationToken.None));
    }

    [Fact]
    public void Night_split_rounds_to_cents_and_ignores_stays_outside_the_range()
    {
        ReportMath.NightsInRange(March1To5, new(2027, 3, 5), new(2027, 3, 8), 3, 100m).ShouldBe((1, 33.33m));
        ReportMath.NightsInRange(March1To5, new(2027, 3, 6), new(2027, 3, 8), 2, 100m).ShouldBe((0, 0m));
        ReportMath.NightsInRange(March1To5, new(2027, 2, 1), new(2027, 3, 1), 28, 100m).ShouldBe((0, 0m));
    }
}

public class AccessTests
{
    [Theory]
    [InlineData("Admin", new int[0], 1, true)]
    [InlineData("Admin", new int[0], 7, true)]
    [InlineData("Staff", new int[0], 1, false)]
    [InlineData("Staff", new int[0], 2, false)]
    [InlineData("Staff", new[] { 1 }, 1, true)]
    [InlineData("Staff", new[] { 2, 3 }, 3, true)]
    [InlineData("Staff", new[] { 2, 3 }, 1, false)]
    [InlineData("Staff", new[] { -1 }, 1, false)]
    [InlineData("Guest", new int[0], 1, false)]
    [InlineData("", new int[0], 1, false)]
    public void Staff_read_their_hotel_admin_every_hotel_guests_none(string role, int[] hotels, int hotelId, bool allowed)
    {
        AnalyticsAccess.CanRead(new AnalyticsCaller(role, hotels), hotelId).ShouldBe(allowed);
    }

    [Theory]
    [InlineData("Staff", new[] { 2, 3 }, 2)]
    [InlineData("Staff", new int[0], 1)]
    [InlineData("Staff", new[] { -1 }, 1)]
    [InlineData("Admin", new int[0], 1)]
    public void F72_a_report_without_a_hotel_is_the_staff_members_first_hotel(string role, int[] hotels, int expected)
    {
        AnalyticsAccess.DefaultHotelFor(new AnalyticsCaller(role, hotels)).ShouldBe(expected);
    }
}
