using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Infrastructure.Persistence;
using Booking.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Booking.IntegrationTests.Bookings;

/// <summary>F-13 through the API against PostgreSQL, as <c>booking_app</c>.</summary>
[Collection(PostgresTestGroup.Name)]
public sealed class CreateBookingEndpointTests(PostgresFixture database) : IDisposable
{
    private readonly BookingApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Guest_books_a_free_room()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");

        using var response = await PostAsync(client, new { roomId = 6, checkIn = D(300), checkOut = D(303) });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var booking = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = booking.GetProperty("id").GetGuid();
        response.Headers.Location!.OriginalString.ShouldBe($"/api/bookings/{id}");
        booking.GetProperty("guestId").GetGuid().ShouldBe(SeedData.DemoGuest1Id);
        booking.GetProperty("roomId").GetInt32().ShouldBe(6);
        booking.GetProperty("roomNumber").GetString().ShouldBe("202");
        booking.GetProperty("roomType").GetString().ShouldBe("Deluxe");
        booking.GetProperty("nights").GetInt32().ShouldBe(3);
        booking.GetProperty("status").GetString().ShouldBe("Confirmed");
        booking.GetProperty("totalAmount").GetRawText().ShouldBe("300.00");
        booking.GetProperty("currency").GetString().ShouldBe("USD");
        id.Version.ShouldBe(7);

        await using var context = database.CreateAppContext();
        var stored = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        stored.TotalAmount.ShouldBe(300m);
        stored.GuestId.ShouldBe(SeedData.DemoGuest1Id);
        // pricing-api not configured: the static rate (A-02, ADR 0008).
        stored.PriceSource.ShouldBe(Booking.Domain.Bookings.PriceSource.Static);
    }

    [Fact]
    public async Task Overlapping_booking_is_a_409_room_unavailable()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        using var first = await PostAsync(client, new { roomId = 7, checkIn = D(310), checkOut = D(313) });
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        using var second = await PostAsync(client, new { roomId = 7, checkIn = D(312), checkOut = D(314) });

        await ShouldBeProblemAsync(second, HttpStatusCode.Conflict, "room_unavailable");
    }

    [Fact]
    public async Task Concurrent_requests_for_the_same_room_and_dates_book_it_exactly_once()
    {
        // 20 parallel requests per room on 4 rooms: before the per-room lock, PostgreSQL picked deadlock victims
        // among the losers (40P01) and some answered 500. Every loser must get 409 room_unavailable.
        using var guest1 = await _factory.CreateClientAsAsync("guest1");
        using var guest2 = await _factory.CreateClientAsAsync("guest2");
        var outcomes = new List<string>();
        foreach (var roomId in new[] { 1, 5, 8, 12 })
        {
            var body = new { roomId, checkIn = D(320), checkOut = D(322) };
            var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => PostAsync(i % 2 == 0 ? guest1 : guest2, body)));
            foreach (var response in responses)
            {
                using (response)
                {
                    var code = response.StatusCode == HttpStatusCode.Created
                        ? "created"
                        : (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString();
                    outcomes.Add($"{roomId}:{(int)response.StatusCode}:{code}");
                }
            }
        }

        outcomes.GroupBy(o => o).ToDictionary(g => g.Key, g => g.Count()).ShouldBe(
            new Dictionary<string, int>
            {
                ["1:201:created"] = 1,
                ["1:409:room_unavailable"] = 19,
                ["5:201:created"] = 1,
                ["5:409:room_unavailable"] = 19,
                ["8:201:created"] = 1,
                ["8:409:room_unavailable"] = 19,
                ["12:201:created"] = 1,
                ["12:409:room_unavailable"] = 19,
            },
            ignoreOrder: true);
    }

    [Fact]
    public async Task Server_owned_fields_in_the_body_are_ignored()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var forgedId = Guid.CreateVersion7();

        using var response = await PostAsync(client, new { roomId = 2, checkIn = D(390), checkOut = D(392), id = forgedId, status = "CheckedOut", totalAmount = 1 });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var booking = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        booking.GetProperty("id").GetGuid().ShouldNotBe(forgedId);
        booking.GetProperty("status").GetString().ShouldBe("Confirmed");
        booking.GetProperty("totalAmount").GetRawText().ShouldBe("200.00");
    }

    [Fact]
    public async Task Checkout_day_can_be_booked_by_the_next_guest()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        using var first = await PostAsync(client, new { roomId = 9, checkIn = D(330), checkOut = D(332) });

        using var next = await PostAsync(client, new { roomId = 9, checkIn = D(332), checkOut = D(334) });

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        next.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Unknown_room_is_a_404()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");

        using var response = await PostAsync(client, new { roomId = 999, checkIn = D(340), checkOut = D(341) });

        await ShouldBeProblemAsync(response, HttpStatusCode.NotFound, "room_not_found");
    }

    [Theory]
    [InlineData("""{ "checkIn": "2027-01-10", "checkOut": "2027-01-12" }""", "roomId", "required")]
    [InlineData("""{ "roomId": 1, "checkOut": "2027-01-12" }""", "checkIn", "required")]
    [InlineData("""{ "roomId": 0, "checkIn": "TODAY+1", "checkOut": "TODAY+2" }""", "roomId", "invalid_value")]
    [InlineData("""{ "roomId": 1, "checkIn": "TODAY+5", "checkOut": "TODAY+5" }""", "checkOut", "checkout_after_checkin")]
    [InlineData("""{ "roomId": 1, "checkIn": "2020-01-10", "checkOut": "2020-01-12" }""", "checkIn", "checkin_in_past")]
    [InlineData("""{ "roomId": 1, "checkIn": "TODAY+5", "checkOut": "TODAY+40" }""", "checkOut", "max_stay_exceeded")]
    [InlineData("""{ "roomId": 1, "checkIn": "not-a-date", "checkOut": "TODAY+2" }""", "checkIn", "invalid_format")]
    public async Task Invalid_requests_are_field_errors(string json, string field, string code)
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var body = System.Text.RegularExpressions.Regex.Replace(json, @"TODAY\+(\d+)", m => D(int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)));
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

        using var response = await client.PostAsync(new Uri("/api/bookings", UriKind.Relative), content, Ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        problem.GetProperty("errorCodes").GetProperty(field).EnumerateArray().Select(c => c.GetString()).ShouldContain(code);
    }

    [Fact]
    public async Task Anonymous_callers_get_401()
    {
        using var client = _factory.CreateClient();

        using var response = await PostAsync(client, new { roomId = 1, checkIn = D(350), checkOut = D(351) });

        await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Fact]
    public async Task Guest_cannot_book_for_another_guest()
    {
        using var client = await _factory.CreateClientAsAsync("guest2");

        using var response = await PostAsync(client, new { roomId = 10, checkIn = D(360), checkOut = D(361), guestId = SeedData.DemoGuest1Id });

        await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task Staff_books_for_a_named_guest()
    {
        using var client = await _factory.CreateClientAsAsync("staff");

        using var response = await PostAsync(client, new { roomId = 11, checkIn = D(370), checkOut = D(371), guestId = SeedData.DemoGuest2Id });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("guestId").GetGuid().ShouldBe(SeedData.DemoGuest2Id);
    }

    [Fact]
    public async Task Staff_must_name_an_existing_guest()
    {
        using var client = await _factory.CreateClientAsAsync("staff");

        using var withoutGuest = await PostAsync(client, new { roomId = 11, checkIn = D(380), checkOut = D(381) });
        using var unknownGuest = await PostAsync(client, new { roomId = 11, checkIn = D(380), checkOut = D(381), guestId = Guid.CreateVersion7() });

        var problem = await ShouldBeProblemAsync(withoutGuest, HttpStatusCode.BadRequest, "validation_failed");
        problem.GetProperty("errorCodes").GetProperty("guestId")[0].GetString().ShouldBe("required");
        await ShouldBeProblemAsync(unknownGuest, HttpStatusCode.NotFound, "guest_not_found");
    }

    [Fact]
    public async Task F72_a_room_of_the_named_hotel_is_booked_there_and_listed_with_its_hotel()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");

        using var response = await PostAsync(client, new { roomId = 13, hotelId = 2, checkIn = D(330), checkOut = D(332) });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var booking = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        booking.GetProperty("hotelId").GetInt32().ShouldBe(2);
        booking.GetProperty("roomNumber").GetString().ShouldBe("101");
        var id = booking.GetProperty("id").GetGuid();
        await using var context = database.CreateAppContext();
        (await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == id, Ct)).HotelId.ShouldBe(2);

        var path = $"/api/guests/{SeedData.DemoGuest1Id}/bookings?pageSize=100";
        var all = await client.GetFromJsonAsync<JsonElement>(new Uri(path, UriKind.Relative), Ct);
        var grandOnly = await client.GetFromJsonAsync<JsonElement>(new Uri(path + "&hotelId=1", UriKind.Relative), Ct);
        all.GetProperty("items").EnumerateArray().Single(b => b.GetProperty("id").GetGuid() == id).GetProperty("hotelId").GetInt32().ShouldBe(2);
        grandOnly.GetProperty("items").EnumerateArray().ShouldAllBe(b => b.GetProperty("hotelId").GetInt32() == 1);
    }

    [Fact]
    public async Task F72_a_room_of_another_hotel_is_not_found_and_an_unknown_hotel_is_a_field_error()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");

        // No hotelId is the Grand Hotel, and room 13 is the Red Sea Resort's.
        using var otherHotel = await PostAsync(client, new { roomId = 13, checkIn = D(340), checkOut = D(341) });
        using var unknown = await PostAsync(client, new { roomId = 1, hotelId = 7, checkIn = D(340), checkOut = D(341) });

        await ShouldBeProblemAsync(otherHotel, HttpStatusCode.NotFound, "room_not_found");
        var problem = await ShouldBeProblemAsync(unknown, HttpStatusCode.BadRequest, "validation_failed");
        problem.GetProperty("errorCodes").GetProperty("hotelId")[0].GetString().ShouldBe("unknown_hotel");
    }

    [Fact]
    public async Task F72_the_database_refuses_a_booking_whose_hotel_is_not_its_rooms()
    {
        await using var context = database.CreateWriterContext();
        var stay = Booking.Domain.Bookings.StayPeriod.Create(DateOnly.Parse(D(350), System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(D(351), System.Globalization.CultureInfo.InvariantCulture)).Value;
        context.Add(Booking.Domain.Bookings.Booking.Create(SeedData.DemoGuest1Id, 13, stay, 100m, DateTimeOffset.UtcNow, hotelId: 1));

        var error = await Should.ThrowAsync<DbUpdateException>(() => context.SaveChangesAsync(Ct));

        error.InnerException.ShouldBeOfType<Npgsql.PostgresException>().ConstraintName.ShouldBe("FK_Bookings_Rooms_RoomId_HotelId");
    }


    /// <summary>A date <paramref name="days"/> after today, inside the 18-month booking horizon.</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, object body) =>
        client.PostAsJsonAsync("/api/bookings", body, Ct);

    private static async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("code").GetString().ShouldBe(code);
        return problem;
    }
}
