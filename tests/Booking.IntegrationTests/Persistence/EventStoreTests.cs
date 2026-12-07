using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Application.Abstractions;
using Booking.Contracts;
using Booking.Domain.Bookings;
using Booking.Infrastructure.Auditing;
using Booking.Infrastructure.EventStore;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Booking.IntegrationTests.Persistence;

/// <summary>
/// F-54 (B-21, ADR 0007): every booking change is appended to <c>BookingEvents</c> in the same transaction, the audit
/// log is a projection of that stream, and replaying a stream reproduces the <c>Bookings</c> row.
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class EventStoreTests(PostgresFixture database) : IDisposable
{
    private const string Guest1UserId = "01a24f44-7d89-72b1-a435-16fd6a1413db";

    private readonly BookingApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task A_booking_lifecycle_is_stored_as_three_events_and_replays_to_the_row()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        client.DefaultRequestHeaders.Add("X-Correlation-ID", "f54-lifecycle");
        var id = await BookAsync(client, 9, D(375), D(377));
        using (var changed = await client.PutAsJsonAsync($"/api/bookings/{id}", new { roomId = 10, checkIn = D(375), checkOut = D(378) }, Ct))
        {
            changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await using var context = database.CreateAppContext();
        var afterChange = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        (await BookingReplayer.ReplayAsync(context, id, Ct)).ShouldBe(BookingSnapshot.Of(afterChange));

        using (var cancelled = await client.DeleteAsync(new Uri($"/api/bookings/{id}", UriKind.Relative), Ct))
        {
            cancelled.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var stream = await StreamAsync(context, id);
        stream.Select(e => e.StreamVersion).ShouldBe([1, 2, 3]);
        stream.Select(e => e.EventType).ShouldBe(
            [StoredEventTypes.BookingCreated, StoredEventTypes.BookingDatesChanged, StoredEventTypes.BookingCancelled]);
        stream.ShouldAllBe(e => e.EventVersion == 1);
        stream.Select(e => e.GlobalPosition).ShouldBeInOrder(SortDirection.Ascending);
        foreach (var stored in stream)
        {
            using var metadata = JsonDocument.Parse(stored.Metadata);
            metadata.RootElement.GetProperty("userId").GetString().ShouldBe(Guest1UserId);
            metadata.RootElement.GetProperty("role").GetString().ShouldBe("Guest");
            metadata.RootElement.GetProperty("correlationId").GetString().ShouldBe("f54-lifecycle");
        }

        var created = (BookingCreated)StoredEventSerializer.Deserialize(stream[0]);
        created.RoomId.ShouldBe(9);
        var dates = (BookingUpdated)StoredEventSerializer.Deserialize(stream[1]);
        dates.Previous.RoomId.ShouldBe(9);
        dates.Current.RoomId.ShouldBe(10);

        var row = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        row.Status.ShouldBe(BookingStatus.Cancelled);
        (await BookingReplayer.ReplayAsync(context, id, Ct)).ShouldBe(BookingSnapshot.Of(row));
    }

    [Fact]
    public async Task The_audit_log_has_exactly_one_projected_row_per_stored_event()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var id = await BookAsync(client, 11, D(375), D(376));
        using (var cancelled = await client.DeleteAsync(new Uri($"/api/bookings/{id}", UriKind.Relative), Ct))
        {
            cancelled.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        await using var context = database.CreateAppContext();
        var stream = await StreamAsync(context, id);
        var audit = await context.AuditLog.AsNoTracking()
            .Where(a => a.EntityType == "Booking" && a.EntityId == id.ToString())
            .OrderBy(a => a.Id)
            .ToListAsync(Ct);

        audit.Select(a => a.EventId).ShouldBe(stream.Select(e => (Guid?)e.EventId));
        audit.Select(a => a.Action).ShouldBe(["Created", "Cancelled"]);
        audit.Zip(stream).ShouldAllBe(pair => pair.First.Timestamp == pair.Second.OccurredAt);
    }

    [Fact]
    public async Task Two_writers_on_one_stream_append_once_and_the_loser_is_a_concurrency_conflict()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var id = await BookAsync(client, 12, D(375), D(376));
        await using var first = WriterContext(database.AppConnectionString);
        await using var second = WriterContext(database.AppConnectionString);
        var mine = await first.Bookings.SingleAsync(b => b.Id == id, Ct);
        var theirs = await second.Bookings.SingleAsync(b => b.Id == id, Ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        mine.Cancel(today, DateTimeOffset.UtcNow).IsSuccess.ShouldBeTrue();
        theirs.Cancel(today, DateTimeOffset.UtcNow).IsSuccess.ShouldBeTrue();

        await first.SaveChangesAsync(Ct);
        var error = await Should.ThrowAsync<DbUpdateException>(() => second.SaveChangesAsync(Ct));

        // Either the xmin check on Bookings or the unique stream version stops the loser; both mean "changed meanwhile".
        new PersistenceErrorTranslator().Translate(error).ShouldBe(PersistenceErrors.ConcurrencyConflict);
        await using var context = database.CreateAppContext();
        (await StreamAsync(context, id)).Select(e => e.EventType).ShouldBe([StoredEventTypes.BookingCreated, StoredEventTypes.BookingCancelled]);
        (await context.AuditLog.CountAsync(a => a.EntityType == "Booking" && a.EntityId == id.ToString(), Ct)).ShouldBe(2);
    }

    /// <summary>
    /// The <c>AddEventStore</c> migration gives each existing booking a <c>BookingImported</c> baseline whose version
    /// continues the integration events already published for it (one per audit row), so the next change is newer.
    /// </summary>
    [Fact]
    public async Task Migration_imports_existing_bookings_as_a_baseline_that_replays_and_continues()
    {
        var connection = await database.CreateUnmigratedDatabaseAsync("booking_f54_baseline", Ct);
        await using var context = WriterContext(connection);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("20261207211255_AddPriceSource", cancellationToken: Ct);

        var bookingId = Guid.CreateVersion7();
        var guestId = SeedData.DemoGuest1Id;
        await context.Database.ExecuteSqlAsync($"""
            INSERT INTO "Bookings" ("Id", "GuestId", "RoomId", "HotelId", "CheckIn", "CheckOut", "Status", "TotalAmount", "PriceSource", "CreatedAt", "UpdatedAt")
            VALUES ({bookingId}, {guestId}, 2, 1, DATE '2030-03-01', DATE '2030-03-04', 'Confirmed', 300.00, 'PricingService',
                    TIMESTAMPTZ '2026-12-01 10:00:00.123456+00', TIMESTAMPTZ '2026-12-02 11:30:00.654321+00')
            """, Ct);
        foreach (var action in new[] { "Created", "Updated" })
        {
            await context.Database.ExecuteSqlAsync($"""
                INSERT INTO "AuditLog" ("Action", "EntityType", "EntityId", "Timestamp") VALUES ({action}, 'Booking', {bookingId.ToString()}, now())
                """, Ct);
        }

        await migrator.MigrateAsync(cancellationToken: Ct);

        var baseline = (await StreamAsync(context, bookingId)).ShouldHaveSingleItem();
        baseline.EventType.ShouldBe(StoredEventTypes.BookingImported);
        baseline.StreamVersion.ShouldBe(2, "two integration events were already published for this booking");
        var row = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == bookingId, Ct);
        (await BookingReplayer.ReplayAsync(context, bookingId, Ct)).ShouldBe(BookingSnapshot.Of(row));

        var tracked = await context.Bookings.SingleAsync(b => b.Id == bookingId, Ct);
        tracked.Cancel(DateOnly.FromDateTime(DateTime.UtcNow), DateTimeOffset.UtcNow).IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);

        var stream = await StreamAsync(context, bookingId);
        stream.Select(e => e.StreamVersion).ShouldBe([2, 3]);
        var cancelled = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == bookingId, Ct);
        (await BookingReplayer.ReplayAsync(context, bookingId, Ct)).ShouldBe(BookingSnapshot.Of(cancelled));
    }

    /// <summary>A context with the interceptor the API registers (no acting user, as in tools), so saves append events.</summary>
    private static BookingDbContext WriterContext(string connectionString) =>
        new(new DbContextOptionsBuilder<BookingDbContext>()
            .UseNpgsql(connectionString).AddInterceptors(new AuditInterceptor(currentUser: null)).Options);

    private static Task<List<StoredEvent>> StreamAsync(BookingDbContext context, Guid id) =>
        context.BookingEvents.AsNoTracking()
            .Where(e => e.StreamId == BookingEvents.StreamId(id))
            .OrderBy(e => e.StreamVersion)
            .ToListAsync(Ct);

    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<Guid> BookAsync(HttpClient client, int roomId, string checkIn, string checkOut)
    {
        using var response = await client.PostAsJsonAsync("/api/bookings", new { roomId, checkIn, checkOut }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
