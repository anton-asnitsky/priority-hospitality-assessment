using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Infrastructure.Persistence;
using Booking.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Booking.IntegrationTests.Bookings;

/// <summary>F-18 (R-14): every booking change writes an AuditLog row in the same transaction.</summary>
[Collection(PostgresTestGroup.Name)]
public sealed class BookingAuditTests(PostgresFixture database) : IDisposable
{
    // Users in appsettings.json (Auth:DemoUsers): guest1 and staff.
    private const string Guest1UserId = "01a24f44-7d89-72b1-a435-16fd6a1413db";
    private const string StaffUserId = "01a24f44-7e0b-79ed-8169-8671286522da";

    private readonly BookingApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Created_booking_writes_one_created_row_with_the_actor()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");

        using var response = await PostAsync(client, new { roomId = 3, checkIn = D(400), checkOut = D(402) });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var booking = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = booking.GetProperty("id").GetGuid();
        await using var context = database.CreateAppContext();
        var stored = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        var entry = (await AuditRowsAsync(context, id)).ShouldHaveSingleItem();
        entry.Action.ShouldBe("Created");
        entry.EntityType.ShouldBe("Booking");
        entry.UserId.ShouldBe(Guest1UserId);
        entry.Timestamp.ShouldBe(stored.CreatedAt);
        entry.CorrelationId.ShouldNotBeNullOrWhiteSpace();
        using var changes = JsonDocument.Parse(entry.Changes!);
        changes.RootElement.GetProperty("guestId").GetGuid().ShouldBe(SeedData.DemoGuest1Id);
        changes.RootElement.GetProperty("roomId").GetInt32().ShouldBe(3);
        changes.RootElement.GetProperty("checkIn").GetString().ShouldBe(D(400));
        changes.RootElement.GetProperty("checkOut").GetString().ShouldBe(D(402));
        changes.RootElement.GetProperty("totalAmount").GetDecimal().ShouldBe(200m);
        entry.Changes!.ShouldNotContain("@");
        entry.Changes!.ShouldNotContain("Demo");
    }

    [Fact]
    public async Task Staff_booking_records_the_staff_user_not_the_guest()
    {
        using var client = await _factory.CreateClientAsAsync("staff");

        using var response = await PostAsync(client, new { roomId = 4, checkIn = D(405), checkOut = D(406), guestId = SeedData.DemoGuest2Id });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await using var context = database.CreateAppContext();
        (await AuditRowsAsync(context, id)).ShouldHaveSingleItem().UserId.ShouldBe(StaffUserId);
    }

    [Fact]
    public async Task Rejected_bookings_write_no_audit_rows()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        using var first = await PostAsync(client, new { roomId = 1, checkIn = D(410), checkOut = D(413) });
        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        var before = await CountAsync();

        using var overlap = await PostAsync(client, new { roomId = 1, checkIn = D(411), checkOut = D(412) });
        using var unknownRoom = await PostAsync(client, new { roomId = 999, checkIn = D(411), checkOut = D(412) });

        overlap.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        unknownRoom.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await CountAsync()).ShouldBe(before);
    }

    [Fact]
    public async Task Concurrent_requests_write_exactly_one_row_per_booking()
    {
        // The losers fail on the exclusion constraint (or retry after a deadlock): their audit rows must roll back
        // with them, and a retried save must not write the winner's row twice.
        using var guest1 = await _factory.CreateClientAsAsync("guest1");
        using var guest2 = await _factory.CreateClientAsAsync("guest2");
        var before = await CountAsync();
        var created = new List<Guid>();
        foreach (var roomId in new[] { 2, 6, 10 })
        {
            var body = new { roomId, checkIn = D(420), checkOut = D(423) };
            var responses = await Task.WhenAll(Enumerable.Range(0, 15).Select(i => PostAsync(i % 2 == 0 ? guest1 : guest2, body)));
            foreach (var response in responses)
            {
                using (response)
                {
                    if (response.StatusCode == HttpStatusCode.Created)
                    {
                        created.Add((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());
                    }
                }
            }
        }

        created.Count.ShouldBe(3);
        (await CountAsync()).ShouldBe(before + 3);
        await using var context = database.CreateAppContext();
        foreach (var id in created)
        {
            (await AuditRowsAsync(context, id)).ShouldHaveSingleItem();
        }
    }

    private static Task<List<AuditLogEntry>> AuditRowsAsync(BookingDbContext context, Guid bookingId)
    {
        var entityId = bookingId.ToString();
        return context.AuditLog.AsNoTracking().Where(e => e.EntityType == "Booking" && e.EntityId == entityId).ToListAsync(Ct);
    }

    private async Task<int> CountAsync()
    {
        await using var context = database.CreateAppContext();
        return await context.AuditLog.CountAsync(Ct);
    }

    /// <summary>A date <paramref name="days"/> after today, inside the 18-month booking horizon.</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, object body) =>
        client.PostAsJsonAsync("/api/bookings", body, Ct);
}
