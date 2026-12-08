using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Domain.Bookings;
using Booking.Domain.Rooms;
using Booking.Infrastructure.Persistence;
using Booking.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.IntegrationTests.Rooms;

/// <summary>F-12 against PostgreSQL through the API, connected as <c>booking_app</c> (ADR 0018 rule 8).</summary>
[Collection(PostgresTestGroup.Name)]
public sealed class AvailabilityEndpointTests(PostgresFixture database) : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);
    private readonly BookingApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Free_rooms_are_listed_with_their_price()
    {
        using var client = _factory.CreateClient();

        var result = await SearchAsync(client, D(50), D(53));

        result.GetProperty("checkIn").GetString().ShouldBe(D(50));
        result.GetProperty("checkOut").GetString().ShouldBe(D(53));
        result.GetProperty("nights").GetInt32().ShouldBe(3);
        result.GetProperty("currency").GetString().ShouldBe("USD");
        var rooms = result.GetProperty("rooms").EnumerateArray().ToList();
        rooms.Count.ShouldBe(12);
        var first = rooms[0];
        first.GetProperty("roomId").GetInt32().ShouldBe(1);
        first.GetProperty("roomNumber").GetString().ShouldBe("101");
        first.GetProperty("roomType").GetString().ShouldBe("Standard");
        first.GetProperty("nightlyRate").GetRawText().ShouldBe("100.00");
        first.GetProperty("totalPrice").GetRawText().ShouldBe("300.00");
    }

    [Fact]
    public async Task Overlapping_bookings_block_and_touching_ones_do_not()
    {
        await AddBookingAsync(roomId: 1, D(90), D(93));   // overlaps the search
        await AddBookingAsync(roomId: 2, D(88), D(90));   // ends on check-in: free
        await AddBookingAsync(roomId: 3, D(93), D(95));   // starts on check-out: free
        await AddBookingAsync(roomId: 4, D(81), D(108));   // covers the search
        var cancelled = await AddBookingAsync(roomId: 5, D(91), D(92));
        await CancelAsync(cancelled);
        using var client = _factory.CreateClient();

        var result = await SearchAsync(client, D(90), D(93));

        RoomIds(result).ShouldBe([2, 3, 5, 6, 7, 8, 9, 10, 11, 12]);
    }

    [Fact]
    public async Task Rooms_out_of_service_are_not_offered()
    {
        await SetRoomStatusAsync(12, RoomStatus.Maintenance);
        try
        {
            using var client = _factory.CreateClient();

            var result = await SearchAsync(client, D(130), D(131));

            RoomIds(result).ShouldNotContain(12);
            RoomIds(result).Count.ShouldBe(11);
        }
        finally
        {
            await SetRoomStatusAsync(12, RoomStatus.Active);
        }
    }

    [Fact]
    public async Task No_free_room_is_an_empty_list()
    {
        for (var roomId = 1; roomId <= 12; roomId++)
        {
            await AddBookingAsync(roomId, D(170), D(172));
        }

        using var client = _factory.CreateClient();

        var result = await SearchAsync(client, D(171), D(172));

        result.GetProperty("rooms").GetArrayLength().ShouldBe(0);
        result.GetProperty("currency").GetString().ShouldBe("USD");
    }

    [Theory]
    [InlineData("checkout=2032-01-13", "checkIn", "required")]
    [InlineData("checkin=2032-01-10", "checkOut", "required")]
    [InlineData("checkin=10/01/2032&checkout=2032-01-13", "checkIn", "invalid_format")]
    [InlineData("checkin=2032-01-10&checkout=2032-01-10", "checkOut", "checkout_after_checkin")]
    [InlineData("checkin=2032-01-10&checkout=2032-02-10", "checkOut", "max_stay_exceeded")]
    [InlineData("checkin=2020-01-10&checkout=2020-01-12", "checkIn", "checkin_in_past")]
    [InlineData("checkin=2032-01-10&checkin=2032-01-11&checkout=2032-01-13", "checkIn", "invalid_format")]
    [InlineData("checkin=2032-01-10&checkout=2032-01-12", "checkIn", "checkin_too_far")]
    public async Task Invalid_dates_are_field_errors(string query, string field, string code)
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(new Uri($"/api/rooms/availability?{query}", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("code").GetString().ShouldBe("validation_failed");
        problem.GetProperty("errorCodes").GetProperty(field).EnumerateArray().Select(c => c.GetString()).ShouldContain(code);
    }

    [Fact]
    public async Task Search_is_anonymous()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(new Uri($"/api/rooms/availability?checkin={D(210)}&checkout={D(211)}", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/api/rooms")]
    [InlineData("/api/rooms/availability/x")]
    [InlineData("/api/bookings")]
    public async Task Only_the_search_itself_is_anonymous(string path)
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>A date <paramref name="days"/> after today, inside the 18-month booking horizon.</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("roomType=Suite", new[] { 9, 10, 11, 12 })]
    [InlineData("roomType=standard&roomType=Suite", new[] { 1, 2, 3, 4, 9, 10, 11, 12 })]
    [InlineData("roomType=Deluxe&roomType=Deluxe", new[] { 5, 6, 7, 8 })]
    [InlineData("minPrice=100&maxPrice=100", new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 })]
    [InlineData("minPrice=100.01", new int[0])]
    [InlineData("maxPrice=99.99", new int[0])]
    [InlineData("roomType=Deluxe&minPrice=0&maxPrice=500", new[] { 5, 6, 7, 8 })]
    [InlineData("roomType=&minPrice=&maxPrice=", new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 })]
    public async Task Filters_narrow_the_result_by_room_type_and_nightly_rate(string filters, int[] expected)
    {
        using var client = _factory.CreateClient();

        var result = await SearchAsync(client, D(200), D(202), filters);

        RoomIds(result).ShouldBe(expected);
        result.GetProperty("nights").GetInt32().ShouldBe(2);
    }

    [Theory]
    [InlineData("roomType=Penthouse", "roomType", "invalid_format")]
    [InlineData("roomType=2", "roomType", "invalid_format")]
    [InlineData("minPrice=-1", "minPrice", "invalid_format")]
    [InlineData("minPrice=1e3", "minPrice", "invalid_format")]
    [InlineData("minPrice=1,000", "minPrice", "invalid_format")]
    [InlineData("maxPrice=10&maxPrice=20", "maxPrice", "invalid_format")]
    [InlineData("maxPrice=100001", "maxPrice", "invalid_value")]
    [InlineData("minPrice=150&maxPrice=90", "maxPrice", "invalid_value")]
    public async Task Invalid_filters_are_field_errors(string filters, string field, string code)
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(new Uri($"/api/rooms/availability?checkin={D(200)}&checkout={D(202)}&{filters}", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("code").GetString().ShouldBe("validation_failed");
        problem.GetProperty("errorCodes").GetProperty(field).EnumerateArray().Select(c => c.GetString()).ShouldContain(code);
    }

    [Fact]
    public async Task F72_a_named_hotel_lists_its_own_rooms_and_bookings_elsewhere_do_not_block_them()
    {
        // Room 1 (Grand Hotel "101") is booked; the Red Sea Resort's "101" (room 13) is not.
        await AddBookingAsync(roomId: 1, D(241), D(243));
        using var client = _factory.CreateClient();

        var redSea = await SearchAsync(client, D(241), D(243), "hotelId=2");
        var grand = await SearchAsync(client, D(241), D(243), "hotelId=1");

        RoomIds(redSea).ShouldBe([13, 14, 15, 16, 17, 18, 19, 20]);
        redSea.GetProperty("rooms")[0].GetProperty("roomNumber").GetString().ShouldBe("101");
        RoomIds(grand).ShouldNotContain(1);
        RoomIds(grand).ShouldAllBe(id => id <= 12);
    }

    [Theory]
    [InlineData("hotelId=3", "unknown_hotel")]
    [InlineData("hotelId=0", "unknown_hotel")]
    [InlineData("hotelId=abc", "invalid_format")]
    [InlineData("hotelId=-1", "invalid_format")]
    [InlineData("hotelId=99999999999", "invalid_format")]
    [InlineData("hotelId=1&hotelId=2", "invalid_format")]
    public async Task F72_an_unknown_or_malformed_hotel_is_a_field_error(string hotel, string code)
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(new Uri($"/api/rooms/availability?checkin={D(200)}&checkout={D(202)}&{hotel}", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("errorCodes").GetProperty("hotelId").EnumerateArray().Select(c => c.GetString()).ShouldContain(code);
    }

    private static async Task<JsonElement> SearchAsync(HttpClient client, string checkIn, string checkOut, string filters = "")
    {
        var query = $"checkin={checkIn}&checkout={checkOut}" + (filters.Length > 0 ? $"&{filters}" : "");
        using var response = await client.GetAsync(new Uri($"/api/rooms/availability?{query}", UriKind.Relative), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static List<int> RoomIds(JsonElement result) =>
        [.. result.GetProperty("rooms").EnumerateArray().Select(r => r.GetProperty("roomId").GetInt32())];

    private async Task<BookingEntity> AddBookingAsync(int roomId, string checkIn, string checkOut, int hotelId = 1)
    {
        var stay = StayPeriod.Create(DateOnly.Parse(checkIn, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(checkOut, System.Globalization.CultureInfo.InvariantCulture)).Value;
        var booking = BookingEntity.Create(SeedData.DemoGuest1Id, roomId, stay, 100m * stay.Nights, Now, hotelId);
        // Through the interceptor, so the occupancy read model that search probes is written too (F-55).
        await using var context = database.CreateWriterContext();
        context.Add(booking);
        await context.SaveChangesAsync(Ct);
        return booking;
    }

    private async Task CancelAsync(BookingEntity booking)
    {
        // The domain cancellation (F-15), so the freed nights leave the occupancy read model (F-55).
        await using var context = database.CreateWriterContext();
        var tracked = await context.Bookings.SingleAsync(b => b.Id == booking.Id, Ct);
        tracked.Cancel(DateOnly.FromDateTime(DateTime.UtcNow), DateTimeOffset.UtcNow).IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);
    }

    private async Task SetRoomStatusAsync(int roomId, RoomStatus status)
    {
        // booking_app may only read Rooms (ADR 0018), so room maintenance runs as the owner.
        await using var context = database.CreateMigratorContext();
        var value = status.ToString();
        await context.Database.ExecuteSqlAsync($"""UPDATE "Rooms" SET "Status" = {value} WHERE "Id" = {roomId}""", Ct);
    }
}
