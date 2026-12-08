using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Domain.Bookings;
using Booking.Infrastructure.Persistence;
using Booking.Infrastructure.ReadModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Booking.IntegrationTests.Persistence;

/// <summary>
/// F-55 (B-22, ADR 0007): commands write <c>Bookings</c>; the inline projection keeps <c>read.GuestBookingHistory</c>
/// and <c>read.RoomNightOccupancy</c> in the same transaction; search and guest history read them; a rebuild from the
/// event store reproduces them.
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class ReadModelTests(PostgresFixture database) : IDisposable
{
    private readonly BookingApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Create_change_and_cancel_keep_the_read_models_in_step_and_the_queries_read_them()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var id = await BookAsync(client, 9, D(364), D(366));

        (await NightsAsync(id)).ShouldBe([(9, D(364)), (9, D(365))]);
        var created = await HistoryAsync(id);
        created.RoomNumber.ShouldNotBeNullOrEmpty();
        created.Nights.ShouldBe(2);
        created.Status.ShouldBe(BookingStatus.Confirmed);
        (await SearchAsync(client, D(364), D(367))).ShouldNotContain(9);
        (await ListedAsync(client, id)).GetProperty("roomNumber").GetString().ShouldBe(created.RoomNumber);

        using (var changed = await client.PutAsJsonAsync($"/api/bookings/{id}", new { roomId = 10, checkIn = D(365), checkOut = D(367) }, Ct))
        {
            changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await NightsAsync(id)).ShouldBe([(10, D(365)), (10, D(366))]);
        var moved = await HistoryAsync(id);
        (moved.RoomId, moved.CheckIn, moved.CheckOut, moved.Nights).ShouldBe((10, Day(365), Day(367), 2));
        var free = await SearchAsync(client, D(364), D(367));
        free.ShouldContain(9);
        free.ShouldNotContain(10);
        var listed = await ListedAsync(client, id);
        listed.GetProperty("roomId").GetInt32().ShouldBe(10);
        listed.GetProperty("totalAmount").GetDecimal().ShouldBe(moved.TotalAmount);

        using (var cancelled = await client.DeleteAsync(new Uri($"/api/bookings/{id}", UriKind.Relative), Ct))
        {
            cancelled.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await NightsAsync(id)).ShouldBeEmpty();
        (await HistoryAsync(id)).Status.ShouldBe(BookingStatus.Cancelled);
        (await SearchAsync(client, D(364), D(367))).ShouldContain(10);
        (await ListedAsync(client, id)).GetProperty("status").GetString().ShouldBe("Cancelled");

        await using var context = database.CreateAppContext();
        var row = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        var history = await HistoryAsync(id);
        (history.CreatedAt, history.UpdatedAt).ShouldBe((Micro(row.CreatedAt), Micro(row.UpdatedAt)));
    }

    /// <summary>
    /// On a fresh database: bookings made before F-54/F-55 are backfilled by the migrations, drift is reported, and a
    /// rebuild from the event store restores the read models exactly.
    /// </summary>
    [Fact]
    public async Task Migrations_backfill_the_read_models_and_a_rebuild_from_the_events_repairs_drift()
    {
        var connection = await database.CreateUnmigratedDatabaseAsync("booking_f55_rebuild", Ct);
        await using var owner = PostgresFixture.CreateWriterContext(connection);
        var migrator = owner.GetService<IMigrator>();
        await migrator.MigrateAsync("20261207211255_AddPriceSource", cancellationToken: Ct);
        var confirmed = Guid.CreateVersion7();
        var cancelled = Guid.CreateVersion7();
        await owner.Database.ExecuteSqlAsync($"""
            INSERT INTO "Bookings" ("Id", "GuestId", "RoomId", "HotelId", "CheckIn", "CheckOut", "Status", "TotalAmount", "PriceSource", "CreatedAt", "UpdatedAt")
            VALUES ({confirmed}, {SeedData.DemoGuest1Id}, 2, 1, DATE '2030-03-01', DATE '2030-03-04', 'Confirmed', 300.00, 'Static', now(), now()),
                   ({cancelled}, {SeedData.DemoGuest2Id}, 3, 1, DATE '2030-03-01', DATE '2030-03-02', 'Cancelled', 100.00, 'Static', now(), now())
            """, Ct);

        await migrator.MigrateAsync(cancellationToken: Ct);

        (await ReadModelRebuilder.VerifyAsync(owner, Ct)).ShouldBeEmpty("the SQL backfill equals a replay of the baseline events");
        (await owner.Set<RoomNightOccupancy>().CountAsync(Ct)).ShouldBe(3);
        (await owner.Set<GuestBookingHistory>().SingleAsync(h => h.BookingId == cancelled, Ct)).Status.ShouldBe(BookingStatus.Cancelled);

        // A change through the interceptor, then drift: a lost history row and a night held by a cancelled booking.
        var booking = await owner.Bookings.SingleAsync(b => b.Id == confirmed, Ct);
        booking.Cancel(DateOnly.FromDateTime(DateTime.UtcNow), DateTimeOffset.UtcNow).IsSuccess.ShouldBeTrue();
        await owner.SaveChangesAsync(Ct);
        (await ReadModelRebuilder.VerifyAsync(owner, Ct)).ShouldBeEmpty("the inline projection equals a replay");
        await owner.Database.ExecuteSqlAsync($"""DELETE FROM read."GuestBookingHistory" WHERE "BookingId" = {cancelled}""", Ct);
        await owner.Database.ExecuteSqlAsync($"""
            INSERT INTO read."RoomNightOccupancy" ("RoomId", "Night", "BookingId") VALUES (5, DATE '2030-05-01', {cancelled})
            """, Ct);

        var drift = await ReadModelRebuilder.VerifyAsync(owner, Ct);
        drift.Count.ShouldBe(2);

        var result = await ReadModelRebuilder.RebuildAsync(owner, Ct);

        result.Drift.Count.ShouldBe(2);
        (result.HistoryRows, result.OccupiedNights).ShouldBe((2, 0));
        (await ReadModelRebuilder.VerifyAsync(owner, Ct)).ShouldBeEmpty();
        (await owner.Set<GuestBookingHistory>().CountAsync(Ct)).ShouldBe(2);
        (await owner.Set<RoomNightOccupancy>().CountAsync(Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task A_night_of_a_booking_that_does_not_exist_is_rejected()
    {
        await using var context = database.CreateAppContext();
        context.Add(new RoomNightOccupancy { RoomId = 5, Night = new DateOnly(2031, 1, 1), BookingId = Guid.CreateVersion7() });

        var error = await Should.ThrowAsync<DbUpdateException>(() => context.SaveChangesAsync(Ct));

        error.InnerException.ShouldBeOfType<Npgsql.PostgresException>().SqlState.ShouldBe(Npgsql.PostgresErrorCodes.ForeignKeyViolation);
    }

    [Fact]
    public async Task Booking_app_cannot_rebuild_the_history()
    {
        await using var context = database.CreateAppContext();

        var error = await Should.ThrowAsync<Npgsql.PostgresException>(() =>
            context.Set<GuestBookingHistory>().Where(h => h.BookingId == Guid.Empty).ExecuteDeleteAsync(Ct));

        error.SqlState.ShouldBe(Npgsql.PostgresErrorCodes.InsufficientPrivilege);
    }

    private async Task<List<(int RoomId, string Night)>> NightsAsync(Guid id)
    {
        await using var context = database.CreateAppContext();
        var nights = await context.Set<RoomNightOccupancy>().AsNoTracking()
            .Where(o => o.BookingId == id).OrderBy(o => o.Night).ToListAsync(Ct);
        return [.. nights.Select(o => (o.RoomId, o.Night.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))];
    }

    private async Task<GuestBookingHistory> HistoryAsync(Guid id)
    {
        await using var context = database.CreateAppContext();
        return await context.Set<GuestBookingHistory>().AsNoTracking().SingleAsync(h => h.BookingId == id, Ct);
    }

    private static async Task<List<int>> SearchAsync(HttpClient client, string checkIn, string checkOut)
    {
        using var response = await client.GetAsync(new Uri($"/api/rooms/availability?checkin={checkIn}&checkout={checkOut}", UriKind.Relative), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return [.. body.GetProperty("rooms").EnumerateArray().Select(r => r.GetProperty("roomId").GetInt32())];
    }

    private static async Task<JsonElement> ListedAsync(HttpClient client, Guid id)
    {
        // Other tests book for the same guest too: page until the booking shows up.
        for (var page = 1; ; page++)
        {
            using var response = await client.GetAsync(
                new Uri($"/api/guests/{SeedData.DemoGuest1Id}/bookings?pageSize=100&page={page}", UriKind.Relative), Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var items = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").EnumerateArray().ToList();
            items.ShouldNotBeEmpty($"booking {id} is not in the guest history");
            if (items.FirstOrDefault(i => i.GetProperty("id").GetGuid() == id) is { ValueKind: JsonValueKind.Object } found)
            {
                return found.Clone();
            }
        }
    }

    private static async Task<Guid> BookAsync(HttpClient client, int roomId, string checkIn, string checkOut)
    {
        using var response = await client.PostAsJsonAsync("/api/bookings", new { roomId, checkIn, checkOut }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static DateTimeOffset Micro(DateTimeOffset value) => value.AddTicks(-(value.Ticks % 10));

    private static DateOnly Day(int days) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days);

    private static string D(int days) => Day(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
