using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Application.Abstractions;
using Booking.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.IntegrationTests.Bookings;

/// <summary>F-15: <c>DELETE /api/bookings/{id}</c> through the API against PostgreSQL.</summary>
[Collection(PostgresTestGroup.Name)]
public sealed class CancelBookingEndpointTests(PostgresFixture database) : IDisposable
{
    private readonly BookingApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Cancel_is_a_soft_delete_that_frees_the_room_and_is_audited_once()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var id = await CreateAsync(client, roomId: 2, D(490), D(493));

        using var first = await client.DeleteAsync(Url(id), Ct);
        using var again = await client.DeleteAsync(Url(id), Ct);

        first.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        again.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var read = await client.GetAsync(Url(id), Ct);
        (await read.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("status").GetString().ShouldBe("Cancelled");

        await using var context = database.CreateAppContext();
        (await context.Bookings.AsNoTracking().CountAsync(b => b.Id == id, Ct)).ShouldBe(1);
        var entityId = id.ToString();
        var audit = await context.AuditLog.AsNoTracking().Where(e => e.EntityId == entityId).OrderBy(e => e.Id).Select(e => e.Action).ToListAsync(Ct);
        audit.ShouldBe(["Created", "Cancelled"]);

        // The same nights can be booked again, and search lists the room.
        using var search = await client.GetAsync(new Uri($"/api/rooms/availability?checkIn={D(490)}&checkOut={D(493)}", UriKind.Relative), Ct);
        (await search.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("rooms").EnumerateArray()
            .Select(r => r.GetProperty("roomId").GetInt32()).ShouldContain(2);
        await CreateAsync(client, roomId: 2, D(490), D(493));
    }

    [Fact]
    public async Task Cancelled_booking_cannot_be_changed()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var id = await CreateAsync(client, roomId: 3, D(494), D(496));
        using var cancel = await client.DeleteAsync(Url(id), Ct);

        using var change = await client.PutAsJsonAsync(Url(id), new { roomId = 3, checkIn = D(494), checkOut = D(497) }, Ct);

        cancel.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await ShouldBeProblemAsync(change, HttpStatusCode.Conflict, "booking_not_modifiable");
    }

    [Fact]
    public async Task Staff_cancel_and_other_guests_get_403()
    {
        using var guest1 = await _factory.CreateClientAsAsync("guest1");
        using var guest2 = await _factory.CreateClientAsAsync("guest2");
        using var staff = await _factory.CreateClientAsAsync("staff");
        var id = await CreateAsync(guest1, roomId: 4, D(498), D(500));

        using var other = await guest2.DeleteAsync(Url(id), Ct);
        await ShouldBeProblemAsync(other, HttpStatusCode.Forbidden, "forbidden");
        await using (var context = database.CreateAppContext())
        {
            (await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == id, Ct)).Status.ToString().ShouldBe("Confirmed");
        }

        using var byStaff = await staff.DeleteAsync(Url(id), Ct);
        byStaff.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // The idempotent 204 is only for those who may see the booking: no oracle for "already cancelled".
        using var otherAfterCancel = await guest2.DeleteAsync(Url(id), Ct);
        await ShouldBeProblemAsync(otherAfterCancel, HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task Unknown_booking_is_404_and_anonymous_is_401()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        using var anonymous = _factory.CreateClient();

        using var unknown = await client.DeleteAsync(Url(Guid.CreateVersion7()), Ct);
        using var noToken = await anonymous.DeleteAsync(Url(Guid.CreateVersion7()), Ct);

        await ShouldBeProblemAsync(unknown, HttpStatusCode.NotFound, "booking_not_found");
        await ShouldBeProblemAsync(noToken, HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Theory]
    [InlineData("CheckedIn", 501, 5, "booking_not_modifiable")]
    [InlineData("Confirmed", -2, 6, "booking_not_modifiable")]
    [InlineData("Confirmed", 0, 7, "booking_not_modifiable")]
    [InlineData("Confirmed", 1, 10, null)]
    public async Task Bookings_can_be_cancelled_until_the_day_before_check_in(string status, int checkInDays, int roomId, string? code)
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var id = await CreateAsync(client, roomId, D(501), D(503));
        await using (var owner = database.CreateMigratorContext())
        {
            // Check-in and time travel do not exist yet; the state is set directly as the table owner,
            // relative to the hotel's today (D-09), which can be a day ahead of the UTC date.
            var checkIn = _factory.Services.GetRequiredService<IHotelClock>().Today.AddDays(checkInDays);
            await owner.Database.ExecuteSqlAsync(
                $"""UPDATE "Bookings" SET "Status" = {status}, "CheckIn" = {checkIn}, "CheckOut" = {checkIn.AddDays(2)} WHERE "Id" = {id}""",
                Ct);
        }

        using var response = await client.DeleteAsync(Url(id), Ct);

        if (code is null)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }
        else
        {
            await ShouldBeProblemAsync(response, HttpStatusCode.Conflict, code);
        }
    }

    private static async Task<Guid> CreateAsync(HttpClient client, int roomId, string checkIn, string checkOut)
    {
        using var response = await client.PostAsJsonAsync("/api/bookings", new { roomId, checkIn, checkOut }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static Uri Url(Guid id) => new($"/api/bookings/{id}", UriKind.Relative);

    /// <summary>A date <paramref name="days"/> after today, inside the 18-month booking horizon.</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe(code);
    }
}
