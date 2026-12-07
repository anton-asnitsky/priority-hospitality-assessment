using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Infrastructure.Persistence;
using Booking.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Booking.IntegrationTests.Bookings;

/// <summary>F-14: <c>GET</c> and <c>PUT /api/bookings/{id}</c> through the API against PostgreSQL.</summary>
[Collection(PostgresTestGroup.Name)]
public sealed class BookingDetailsEndpointTests(PostgresFixture database) : IDisposable
{
    private readonly BookingApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Owner_and_staff_read_a_booking_other_guests_get_403()
    {
        using var guest1 = await _factory.CreateClientAsAsync("guest1");
        using var guest2 = await _factory.CreateClientAsAsync("guest2");
        using var staff = await _factory.CreateClientAsAsync("staff");
        var id = await CreateAsync(guest1, roomId: 2, D(440), D(442));

        using var own = await guest1.GetAsync(Url(id), Ct);
        using var byStaff = await staff.GetAsync(Url(id), Ct);
        using var other = await guest2.GetAsync(Url(id), Ct);

        own.StatusCode.ShouldBe(HttpStatusCode.OK);
        var booking = await own.Content.ReadFromJsonAsync<JsonElement>(Ct);
        booking.GetProperty("id").GetGuid().ShouldBe(id);
        booking.GetProperty("roomNumber").GetString().ShouldBe("102");
        booking.GetProperty("totalAmount").GetRawText().ShouldBe("200.00");
        byStaff.StatusCode.ShouldBe(HttpStatusCode.OK);
        await ShouldBeProblemAsync(other, HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task Unknown_or_malformed_ids_are_404_and_anonymous_is_401()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        using var anonymous = _factory.CreateClient();

        using var unknown = await client.GetAsync(Url(Guid.CreateVersion7()), Ct);
        using var malformed = await client.GetAsync(new Uri("/api/bookings/not-a-guid", UriKind.Relative), Ct);
        using var noToken = await anonymous.GetAsync(Url(Guid.CreateVersion7()), Ct);

        await ShouldBeProblemAsync(unknown, HttpStatusCode.NotFound, "booking_not_found");
        malformed.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await ShouldBeProblemAsync(noToken, HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Fact]
    public async Task Owner_moves_a_booking_and_the_total_and_audit_follow()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var id = await CreateAsync(client, roomId: 3, D(445), D(447));

        using var response = await PutAsync(client, id, new { roomId = 7, checkIn = D(445), checkOut = D(449) });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var booking = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        booking.GetProperty("roomId").GetInt32().ShouldBe(7);
        booking.GetProperty("roomType").GetString().ShouldBe("Deluxe");
        booking.GetProperty("nights").GetInt32().ShouldBe(4);
        booking.GetProperty("totalAmount").GetRawText().ShouldBe("400.00");
        booking.GetProperty("updatedAt").GetDateTimeOffset().ShouldBeGreaterThan(booking.GetProperty("createdAt").GetDateTimeOffset());

        await using var context = database.CreateAppContext();
        var stored = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        stored.RoomId.ShouldBe(7);
        stored.TotalAmount.ShouldBe(400m);
        var entityId = id.ToString();
        var audit = await context.AuditLog.AsNoTracking().Where(e => e.EntityId == entityId).OrderBy(e => e.Id).ToListAsync(Ct);
        audit.Select(e => e.Action).ShouldBe(["Created", "Updated"]);
        using var changes = JsonDocument.Parse(audit[1].Changes!);
        changes.RootElement.EnumerateObject().Select(p => p.Name).Order().ShouldBe(["checkOut", "roomId", "totalAmount"]);
        changes.RootElement.GetProperty("roomId").GetProperty("from").GetInt32().ShouldBe(3);
        changes.RootElement.GetProperty("roomId").GetProperty("to").GetInt32().ShouldBe(7);
    }

    [Fact]
    public async Task Availability_is_rechecked_excluding_the_booking_itself()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var mine = await CreateAsync(client, roomId: 4, D(450), D(454));
        await CreateAsync(client, roomId: 4, D(454), D(456));

        // Shrinking or shifting inside its own nights overlaps only itself.
        using var shrink = await PutAsync(client, mine, new { roomId = 4, checkIn = D(451), checkOut = D(453) });
        using var clash = await PutAsync(client, mine, new { roomId = 4, checkIn = D(452), checkOut = D(455) });

        shrink.StatusCode.ShouldBe(HttpStatusCode.OK);
        await ShouldBeProblemAsync(clash, HttpStatusCode.Conflict, "room_unavailable");
        await using var context = database.CreateAppContext();
        var stored = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == mine, Ct);
        stored.CheckOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture).ShouldBe(D(453));
        (await UpdatedAuditRowsAsync(mine)).ShouldBe(1);
    }

    [Theory]
    [InlineData("Cancelled", 460, 5)]
    [InlineData("CheckedIn", 460, 6)]
    [InlineData("Confirmed", 0, 8)]
    [InlineData("Confirmed", -2, 9)]
    public async Task Cancelled_checked_in_or_due_bookings_are_not_modifiable(string status, int checkInDays, int roomId)
    {
        // Changes close at the end of the day before check-in (Anton, 2026-12-07).
        using var client = await _factory.CreateClientAsAsync("guest1");
        var id = await CreateAsync(client, roomId, D(460), D(462));
        await using (var owner = database.CreateMigratorContext())
        {
            // F-15, check-in and time travel do not exist yet; the state is set directly as the table owner.
            var checkIn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(checkInDays);
            await owner.Database.ExecuteSqlAsync(
                $"""UPDATE "Bookings" SET "Status" = {status}, "CheckIn" = {checkIn}, "CheckOut" = {checkIn.AddDays(2)} WHERE "Id" = {id}""",
                Ct);
        }

        using var response = await PutAsync(client, id, new { roomId, checkIn = D(463), checkOut = D(465) });

        await ShouldBeProblemAsync(response, HttpStatusCode.Conflict, "booking_not_modifiable");
    }

    [Fact]
    public async Task Another_guest_cannot_change_a_booking()
    {
        using var guest1 = await _factory.CreateClientAsAsync("guest1");
        using var guest2 = await _factory.CreateClientAsAsync("guest2");
        var id = await CreateAsync(guest1, roomId: 9, D(466), D(468));

        using var response = await PutAsync(guest2, id, new { roomId = 9, checkIn = D(466), checkOut = D(469) });

        await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden, "forbidden");
        await using var context = database.CreateAppContext();
        var stored = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        stored.CheckOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture).ShouldBe(D(468));
        stored.TotalAmount.ShouldBe(200m);
        (await UpdatedAuditRowsAsync(id)).ShouldBe(0);
    }

    [Fact]
    public async Task Staff_change_a_guests_booking_and_server_owned_fields_are_ignored()
    {
        using var guest1 = await _factory.CreateClientAsAsync("guest1");
        using var staff = await _factory.CreateClientAsAsync("staff");
        var id = await CreateAsync(guest1, roomId: 10, D(470), D(472));

        using var response = await PutAsync(staff, id, new { roomId = 10, checkIn = D(470), checkOut = D(473), guestId = SeedData.DemoGuest2Id, status = "CheckedOut", totalAmount = 1, hotelId = 99, id = Guid.CreateVersion7() });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var booking = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        booking.GetProperty("id").GetGuid().ShouldBe(id);
        booking.GetProperty("guestId").GetGuid().ShouldBe(SeedData.DemoGuest1Id);
        booking.GetProperty("status").GetString().ShouldBe("Confirmed");
        booking.GetProperty("totalAmount").GetRawText().ShouldBe("300.00");
        await using var context = database.CreateAppContext();
        var stored = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        stored.HotelId.ShouldBe(1);
        stored.GuestId.ShouldBe(SeedData.DemoGuest1Id);
    }

    [Fact]
    public async Task Invalid_bodies_are_field_errors()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var id = await CreateAsync(client, roomId: 11, D(474), D(476));

        using var missing = await PutAsync(client, id, new { checkIn = D(474), checkOut = D(476) });
        using var past = await PutAsync(client, id, new { roomId = 11, checkIn = "2020-01-10", checkOut = "2020-01-12" });
        using var unknownRoom = await PutAsync(client, id, new { roomId = 999, checkIn = D(474), checkOut = D(476) });

        (await ShouldBeProblemAsync(missing, HttpStatusCode.BadRequest, "validation_failed"))
            .GetProperty("errorCodes").GetProperty("roomId")[0].GetString().ShouldBe("required");
        (await ShouldBeProblemAsync(past, HttpStatusCode.BadRequest, "validation_failed"))
            .GetProperty("errorCodes").GetProperty("checkIn")[0].GetString().ShouldBe("checkin_in_past");
        await ShouldBeProblemAsync(unknownRoom, HttpStatusCode.NotFound, "room_not_found");
    }

    [Fact]
    public async Task Concurrent_changes_that_read_a_stale_row_fail_with_concurrency_conflict()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var id = await CreateAsync(client, roomId: 12, D(480), D(482));

        // Each request asks for a different length of stay; xmin makes a request that read a stale row fail.
        var responses = await Task.WhenAll(Enumerable.Range(1, 8).Select(n => PutAsync(client, id, new { roomId = 12, checkIn = D(480), checkOut = D(482 + n) })));
        var outcomes = new List<string>();
        foreach (var response in responses)
        {
            using (response)
            {
                outcomes.Add(response.StatusCode == HttpStatusCode.OK
                    ? "ok"
                    : (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString()!);
            }
        }

        outcomes.ShouldAllBe(o => o == "ok" || o == "concurrency_conflict");
        outcomes.ShouldContain("ok");
        await using var context = database.CreateAppContext();
        var entityId = id.ToString();
        var updates = await context.AuditLog.CountAsync(e => e.EntityId == entityId && e.Action == "Updated", Ct);
        updates.ShouldBe(outcomes.Count(o => o == "ok"));
    }

    private async Task<int> UpdatedAuditRowsAsync(Guid bookingId)
    {
        await using var context = database.CreateAppContext();
        var entityId = bookingId.ToString();
        return await context.AuditLog.CountAsync(e => e.EntityId == entityId && e.Action == "Updated", Ct);
    }

    private static async Task<Guid> CreateAsync(HttpClient client, int roomId, string checkIn, string checkOut)
    {
        using var response = await client.PostAsJsonAsync("/api/bookings", new { roomId, checkIn, checkOut }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static Uri Url(Guid id) => new($"/api/bookings/{id}", UriKind.Relative);

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, Guid id, object body) =>
        client.PutAsJsonAsync(Url(id), body, Ct);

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
