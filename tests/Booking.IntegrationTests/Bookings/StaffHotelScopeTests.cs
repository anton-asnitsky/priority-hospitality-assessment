using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Domain.Guests;
using Booking.IntegrationTests.Persistence;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Booking.IntegrationTests.Bookings;

/// <summary>
/// F-72 part 2 (T-19): a Staff member works at the hotels in the token's <c>hotel_ids</c> claim and reaches only
/// their bookings. Demo users: <c>staff</c> at the Grand Hotel (1), <c>staff2</c> at the Red Sea Resort (2).
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class StaffHotelScopeTests(PostgresFixture database) : IDisposable
{
    private readonly BookingApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Theory]
    [InlineData("staff", "staff-demo", new[] { "1" })]
    [InlineData("staff2", "staff2-demo", new[] { "2" })]
    [InlineData("admin", "admin-demo", new string[0])]
    [InlineData("guest1", "guest1-demo", new string[0])]
    public async Task Only_staff_tokens_carry_their_hotels(string username, string password, string[] hotels)
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/auth/token", new { username, password }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("accessToken").GetString()!;
        var jwt = new JsonWebToken(token);
        jwt.Claims.Where(c => c.Type == "hotel_ids").Select(c => c.Value).ShouldBe(hotels);
    }

    [Fact]
    public async Task Staff_of_another_hotel_cannot_read_change_or_cancel_a_booking()
    {
        var guestId = await AddGuestAsync();
        using var staff = await _factory.CreateClientAsAsync("staff");
        using var staff2 = await _factory.CreateClientAsAsync("staff2");
        using var admin = await _factory.CreateClientAsAsync("admin");
        var resort = await CreateAsync(staff2, guestId, roomId: 14, hotelId: 2, D(176), D(178));

        using var read = await staff.GetAsync(Url(resort), Ct);
        using var change = await staff.PutAsJsonAsync(Url(resort), new { roomId = 14, checkIn = D(176), checkOut = D(179) }, Ct);
        using var cancel = await staff.DeleteAsync(Url(resort), Ct);
        using var own = await staff2.GetAsync(Url(resort), Ct);
        using var byAdmin = await admin.GetAsync(Url(resort), Ct);

        await ShouldBeForbiddenAsync(read);
        await ShouldBeForbiddenAsync(change);
        await ShouldBeForbiddenAsync(cancel);
        own.StatusCode.ShouldBe(HttpStatusCode.OK);
        var booking = await own.Content.ReadFromJsonAsync<JsonElement>(Ct);
        booking.GetProperty("hotelId").GetInt32().ShouldBe(2);
        booking.GetProperty("status").GetString().ShouldBe("Confirmed");
        byAdmin.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Staff_book_only_at_their_own_hotel()
    {
        var guestId = await AddGuestAsync();
        using var staff = await _factory.CreateClientAsAsync("staff");
        using var staff2 = await _factory.CreateClientAsAsync("staff2");

        // No hotelId is the Grand Hotel, which staff2 does not work at.
        using var grand = await staff2.PostAsJsonAsync("/api/bookings", new { roomId = 1, checkIn = D(181), checkOut = D(182), guestId }, Ct);
        using var resort = await staff.PostAsJsonAsync("/api/bookings", new { roomId = 15, hotelId = 2, checkIn = D(181), checkOut = D(182), guestId }, Ct);

        await ShouldBeForbiddenAsync(grand);
        await ShouldBeForbiddenAsync(resort);
    }

    [Fact]
    public async Task A_guests_history_shows_staff_only_their_hotels_bookings()
    {
        var guestId = await AddGuestAsync();
        using var staff = await _factory.CreateClientAsAsync("staff");
        using var staff2 = await _factory.CreateClientAsAsync("staff2");
        using var admin = await _factory.CreateClientAsAsync("admin");
        var grand = await CreateAsync(staff, guestId, roomId: 10, hotelId: 1, D(185), D(187));
        var resort = await CreateAsync(staff2, guestId, roomId: 16, hotelId: 2, D(190), D(192));

        var byStaff = await ListAsync(staff, guestId, "");
        var byStaff2 = await ListAsync(staff2, guestId, "");
        var widened = await ListAsync(staff2, guestId, "?hotelId=1");
        var byAdmin = await ListAsync(admin, guestId, "");
        var adminFiltered = await ListAsync(admin, guestId, "?hotelId=2");

        Ids(byStaff).ShouldBe([grand]);
        Ids(byStaff2).ShouldBe([resort]);
        Ids(widened).ShouldBeEmpty();
        widened.GetProperty("totalCount").GetInt32().ShouldBe(0);
        Ids(byAdmin).ShouldBe([resort, grand]);
        Ids(adminFiltered).ShouldBe([resort]);
    }

    [Fact]
    public async Task Staff_read_preferences_only_of_guests_staying_at_their_hotel()
    {
        // DBA review: the hotel filter of the recent-stay check, against PostgreSQL.
        var guestId = await AddGuestAsync();
        using var staff = await _factory.CreateClientAsAsync("staff");
        using var staff2 = await _factory.CreateClientAsAsync("staff2");
        await CreateAsync(staff, guestId, roomId: 11, hotelId: 1, D(195), D(196));

        using var ownHotel = await staff.GetAsync(new Uri($"/api/guests/{guestId}/preferences", UriKind.Relative), Ct);
        using var otherHotel = await staff2.GetAsync(new Uri($"/api/guests/{guestId}/preferences", UriKind.Relative), Ct);

        ownHotel.StatusCode.ShouldBe(HttpStatusCode.OK);
        await ShouldBeForbiddenAsync(otherHotel);
    }

    private async Task<Guid> AddGuestAsync()
    {
        var id = Guid.CreateVersion7();
        await using var owner = database.CreateMigratorContext();
        owner.Guests.Add(Guest.Create(id, "Scope", "Test", $"scope-{id:N}@grandhotel.example", "+1-202-555-0198"));
        await owner.SaveChangesAsync(Ct);
        return id;
    }

    private static async Task<Guid> CreateAsync(HttpClient client, Guid guestId, int roomId, int hotelId, string checkIn, string checkOut)
    {
        using var response = await client.PostAsJsonAsync("/api/bookings", new { roomId, hotelId, checkIn, checkOut, guestId }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> ListAsync(HttpClient client, Guid guestId, string query)
    {
        using var response = await client.GetAsync(new Uri($"/api/guests/{guestId}/bookings{query}", UriKind.Relative), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static Guid[] Ids(JsonElement page) =>
        [.. page.GetProperty("items").EnumerateArray().Select(b => b.GetProperty("id").GetGuid())];

    private static Uri Url(Guid id) => new($"/api/bookings/{id}", UriKind.Relative);

    /// <summary>A date <paramref name="days"/> after today, inside the 18-month booking horizon.</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task ShouldBeForbiddenAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("code").GetString().ShouldBe("forbidden");
    }
}
