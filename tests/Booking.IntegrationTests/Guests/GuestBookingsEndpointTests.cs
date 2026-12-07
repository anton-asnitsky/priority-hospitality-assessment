using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Domain.Guests;
using Booking.Infrastructure.Persistence;
using Booking.IntegrationTests.Persistence;

namespace Booking.IntegrationTests.Guests;

/// <summary>F-16: <c>GET /api/guests/{id}/bookings</c> through the API against PostgreSQL.</summary>
[Collection(PostgresTestGroup.Name)]
public sealed class GuestBookingsEndpointTests(PostgresFixture database) : IDisposable
{
    private readonly BookingApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Staff_page_and_filter_a_guests_history_newest_check_in_first()
    {
        // A guest of its own, so the counts do not depend on bookings made by other tests.
        var guestId = await AddGuestAsync();
        using var staff = await _factory.CreateClientAsAsync("staff");
        var early = await CreateAsync(staff, guestId, roomId: 11, D(510), D(512));
        var middle = await CreateAsync(staff, guestId, roomId: 11, D(515), D(517));
        var late = await CreateAsync(staff, guestId, roomId: 11, D(520), D(523));
        using (var cancel = await staff.DeleteAsync(new Uri($"/api/bookings/{middle}", UriKind.Relative), Ct))
        {
            cancel.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var all = await ListAsync(staff, guestId, "");
        var second = await ListAsync(staff, guestId, "?page=2&pageSize=2");
        var cancelled = await ListAsync(staff, guestId, "?status=cancelled");
        var beyond = await ListAsync(staff, guestId, "?page=5");

        Ids(all).ShouldBe([late, middle, early]);
        all.GetProperty("totalCount").GetInt32().ShouldBe(3);
        all.GetProperty("page").GetInt32().ShouldBe(1);
        all.GetProperty("pageSize").GetInt32().ShouldBe(20);
        all.GetProperty("items")[0].GetProperty("roomNumber").GetString().ShouldBe("303");
        all.GetProperty("items")[0].GetProperty("nights").GetInt32().ShouldBe(3);
        Ids(second).ShouldBe([early]);
        second.GetProperty("totalCount").GetInt32().ShouldBe(3);
        Ids(cancelled).ShouldBe([middle]);
        Ids(beyond).ShouldBeEmpty();
        beyond.GetProperty("totalCount").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task Guest_reads_their_own_history_only()
    {
        using var guest1 = await _factory.CreateClientAsAsync("guest1");
        using var guest2 = await _factory.CreateClientAsAsync("guest2");
        using (var booked = await guest1.PostAsJsonAsync("/api/bookings", new { roomId = 1, checkIn = D(505), checkOut = D(506) }, Ct))
        {
            booked.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        var own = await ListAsync(guest1, SeedData.DemoGuest1Id, "?pageSize=100");
        using var other = await guest2.GetAsync(Url(SeedData.DemoGuest1Id, ""), Ct);
        using var unknownForGuest = await guest2.GetAsync(Url(Guid.CreateVersion7(), ""), Ct);

        var items = own.GetProperty("items").EnumerateArray().ToList();
        items.ShouldNotBeEmpty();
        items.ShouldAllBe(b => b.GetProperty("guestId").GetGuid() == SeedData.DemoGuest1Id);
        var checkIns = items.Select(b => b.GetProperty("checkIn").GetString()!).ToList();
        checkIns.ShouldBe(checkIns.OrderDescending(StringComparer.Ordinal).ToList());
        await ShouldBeProblemAsync(other, HttpStatusCode.Forbidden, "forbidden");

        // Another guest's id is 403 whether or not it exists: no existence oracle for guests.
        await ShouldBeProblemAsync(unknownForGuest, HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task Unknown_guest_is_404_for_staff_and_anonymous_is_401()
    {
        using var staff = await _factory.CreateClientAsAsync("staff");
        using var anonymous = _factory.CreateClient();

        using var unknown = await staff.GetAsync(Url(Guid.CreateVersion7(), ""), Ct);
        using var noToken = await anonymous.GetAsync(Url(SeedData.DemoGuest1Id, ""), Ct);

        await ShouldBeProblemAsync(unknown, HttpStatusCode.NotFound, "guest_not_found");
        await ShouldBeProblemAsync(noToken, HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Theory]
    [InlineData("?page=0", "page", "invalid_value")]
    [InlineData("?page=-1", "page", "invalid_format")]
    [InlineData("?page=1&page=2", "page", "invalid_format")]
    [InlineData("?pageSize=101", "pageSize", "invalid_value")]
    [InlineData("?pageSize=abc", "pageSize", "invalid_format")]
    [InlineData("?status=Unknown", "status", "invalid_format")]
    [InlineData("?status=1", "status", "invalid_format")]
    public async Task Invalid_query_values_are_field_errors(string query, string field, string code)
    {
        using var client = await _factory.CreateClientAsAsync("guest1");

        using var response = await client.GetAsync(Url(SeedData.DemoGuest1Id, query), Ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        problem.GetProperty("errorCodes").GetProperty(field)[0].GetString().ShouldBe(code);
    }

    private async Task<Guid> AddGuestAsync()
    {
        var id = Guid.CreateVersion7();
        await using var owner = database.CreateMigratorContext();
        owner.Guests.Add(Guest.Create(id, "History", "Test", $"history-{id:N}@grandhotel.example", "+1-202-555-0199"));
        await owner.SaveChangesAsync(Ct);
        return id;
    }

    private static async Task<Guid> CreateAsync(HttpClient client, Guid guestId, int roomId, string checkIn, string checkOut)
    {
        using var response = await client.PostAsJsonAsync("/api/bookings", new { roomId, checkIn, checkOut, guestId }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> ListAsync(HttpClient client, Guid guestId, string query)
    {
        using var response = await client.GetAsync(Url(guestId, query), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static List<Guid> Ids(JsonElement page) =>
        [.. page.GetProperty("items").EnumerateArray().Select(b => b.GetProperty("id").GetGuid())];

    private static Uri Url(Guid guestId, string query) => new($"/api/guests/{guestId}/bookings{query}", UriKind.Relative);

    /// <summary>A date <paramref name="days"/> after today, inside the 18-month booking horizon.</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("code").GetString().ShouldBe(code);
        return problem;
    }
}
