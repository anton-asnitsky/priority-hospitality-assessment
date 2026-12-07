using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Application.Rooms;
using Booking.Domain.Bookings;
using Booking.Domain.Rooms;
using Booking.Infrastructure.Persistence;
using Booking.Infrastructure.Rooms;
using Booking.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Booking.Domain.Bookings.Booking;

namespace Booking.IntegrationTests.Rooms;

/// <summary>
/// F-51 (ADR 0013) with a real Redis and two API instances. A booking written straight to the database bypasses
/// invalidation on purpose: a search that still offers the room proves the answer came from the cache.
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class AvailabilityCacheTests(PostgresFixture database, RedisFixture redis) : IClassFixture<RedisFixture>, IDisposable
{
    private readonly CachedApiFactory _a = new(database, redis);
    private readonly CachedApiFactory _b = new(database, redis);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _a.Dispose();
        _b.Dispose();
    }

    [Fact]
    public async Task Without_redis_one_instance_caches_in_memory_and_refreshes_on_its_own_bookings()
    {
        using var core = new BookingApiFactory(database);
        using var client = await core.CreateClientAsAsync("guest1");
        (await RoomIdsAsync(client, D(220), D(222))).ShouldContain(5);
        await AddBookingDirectlyAsync(6, D(220), D(222));
        (await RoomIdsAsync(client, D(220), D(222))).ShouldContain(6, "served from memory");

        await BookAsync(client, 5, D(220), D(222));

        var rooms = await RoomIdsAsync(client, D(220), D(222));
        rooms.ShouldNotContain(5);
        rooms.ShouldNotContain(6, "the refreshed month is read from the database again");
    }

    [Fact]
    public async Task The_acl_user_is_never_denied_a_command()
    {
        using var a = await _a.CreateClientAsAsync("guest1");
        await RoomIdsAsync(a, D(280), D(281));
        await BookAsync(a, 12, D(280), D(281));
        await RoomIdsAsync(a, D(280), D(281));
        using var ready = await a.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);

        (await ready.Content.ReadAsStringAsync(Ct)).ShouldBe("Healthy");
        (await redis.AclLogAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_result_cached_by_one_instance_is_served_by_the_other()
    {
        using var a = _a.CreateClient();
        using var b = _b.CreateClient();
        (await RoomIdsAsync(a, D(230), D(232))).ShouldContain(7);

        await AddBookingDirectlyAsync(7, D(230), D(232));

        (await RoomIdsAsync(b, D(230), D(232))).ShouldContain(7, "B reads A's entry from Redis");
        (await RoomIdsAsync(a, D(230), D(233))).ShouldNotContain(7, "another stay is another key");
        (await redis.ExecAsync("--scan", "--pattern", "avail:v1:h1:*")).ShouldNotBeEmpty();
    }

    [Fact]
    public async Task A_booking_on_one_instance_is_visible_on_the_other_at_once()
    {
        using var a = await _a.CreateClientAsAsync("guest1");
        using var b = _b.CreateClient();
        (await RoomIdsAsync(b, D(240), D(242))).ShouldContain(8);

        var booking = await BookAsync(a, 8, D(240), D(242));

        (await RoomIdsAsync(b, D(240), D(242))).ShouldNotContain(8, "no L1 wait: the month's generation changed");
        using var cancel = await a.DeleteAsync(new Uri($"/api/bookings/{booking}", UriKind.Relative), Ct);
        cancel.IsSuccessStatusCode.ShouldBeTrue();
        (await RoomIdsAsync(b, D(240), D(242))).ShouldContain(8, "a cancellation frees the room in search at once");
    }

    [Fact]
    public async Task Moving_a_booking_refreshes_its_old_and_new_months_but_not_others()
    {
        using var a = await _a.CreateClientAsAsync("guest1");
        var (oldIn, oldOut, newIn, newOut, otherIn, otherOut) = (D(250), D(251), D(285), D(286), D(265), D(266));
        var otherMonth = MonthOf(otherIn) != MonthOf(oldIn) && MonthOf(otherIn) != MonthOf(newIn);
        var booking = await BookAsync(a, 9, oldIn, oldOut);
        (await RoomIdsAsync(a, oldIn, oldOut)).ShouldNotContain(9);
        (await RoomIdsAsync(a, newIn, newOut)).ShouldContain(9);
        (await RoomIdsAsync(a, otherIn, otherOut)).ShouldContain(10);
        await AddBookingDirectlyAsync(10, otherIn, otherOut);

        using var move = await a.PutAsJsonAsync($"/api/bookings/{booking}", new { roomId = 9, checkIn = newIn, checkOut = newOut }, Ct);

        move.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await RoomIdsAsync(a, oldIn, oldOut)).ShouldContain(9, "the old month was refreshed");
        (await RoomIdsAsync(a, newIn, newOut)).ShouldNotContain(9, "the new month was refreshed");
        if (otherMonth)
        {
            (await RoomIdsAsync(a, otherIn, otherOut)).ShouldContain(10, "an untouched month stays cached");
        }
    }

    [Fact]
    public async Task A_search_that_read_the_old_state_cannot_cache_it_past_a_booking()
    {
        var gate = new SearchGate();
        using var gated = new CachedApiFactory(database, redis, gate);
        using var a = gated.CreateClient();
        using var b = await _b.CreateClientAsAsync("guest1");
        gate.Arm();

        // The search reads the database (room 4 free), then waits while the booking commits and renews the month.
        var inFlight = RoomIdsAsync(a, D(288), D(289));
        await gate.Reached.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await BookAsync(b, 4, D(288), D(289));
        gate.Release();
        (await inFlight).ShouldContain(4, "it answered from the state it read");

        (await RoomIdsAsync(a, D(288), D(289))).ShouldNotContain(4, "its late write went under the old token, which no search uses any more");
    }

    [Fact]
    public async Task Search_and_booking_keep_working_while_redis_is_down()
    {
        using var a = await _a.CreateClientAsAsync("guest1");
        (await RoomIdsAsync(a, D(270), D(272))).ShouldContain(11);
        await redis.PauseAsync(Ct);
        try
        {
            using var ready = await a.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);
            ready.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await ready.Content.ReadAsStringAsync(Ct)).ShouldBe("Degraded");

            await BookAsync(a, 11, D(270), D(272));

            (await RoomIdsAsync(a, D(270), D(272))).ShouldNotContain(11, "searches go to the database");
        }
        finally
        {
            await redis.UnpauseAsync(Ct);
        }
    }

    [Fact]
    public async Task Redis_holds_only_availability_keys()
    {
        using var a = _a.CreateClient();
        await RoomIdsAsync(a, D(275), D(276));

        var keys = (await redis.ExecAsync("--scan")).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        keys.ShouldNotBeEmpty();
        keys.ShouldAllBe(key => key.StartsWith("avail:v1:h1:", StringComparison.Ordinal));
    }

    /// <summary>A date <paramref name="days"/> after today; 220..290 is used by no other test.</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string MonthOf(string date) => date[..7];

    private static async Task<List<int>> RoomIdsAsync(HttpClient client, string checkIn, string checkOut)
    {
        using var response = await client.GetAsync(new Uri($"/api/rooms/availability?checkin={checkIn}&checkout={checkOut}", UriKind.Relative), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return [.. result.GetProperty("rooms").EnumerateArray().Select(r => r.GetProperty("roomId").GetInt32())];
    }

    private static async Task<Guid> BookAsync(HttpClient client, int roomId, string checkIn, string checkOut)
    {
        using var response = await client.PostAsJsonAsync("/api/bookings", new { roomId, checkIn, checkOut }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task AddBookingDirectlyAsync(int roomId, string checkIn, string checkOut)
    {
        var stay = StayPeriod.Create(DateOnly.Parse(checkIn, CultureInfo.InvariantCulture), DateOnly.Parse(checkOut, CultureInfo.InvariantCulture)).Value;
        // Through the interceptor, so the occupancy read model that search probes is written too (F-55).
        await using var context = database.CreateWriterContext();
        context.Add(BookingEntity.Create(SeedData.DemoGuest1Id, roomId, stay, 100m * stay.Nights, DateTimeOffset.UtcNow));
        await context.SaveChangesAsync(Ct);
    }

    private sealed class CachedApiFactory(PostgresFixture database, RedisFixture redis, SearchGate? gate = null) : BookingApiFactory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("ConnectionStrings:Redis", redis.ConnectionString);
            if (gate is not null)
            {
                builder.ConfigureTestServices(services => services.AddScoped<IAvailabilityQuery>(
                    provider => new GatedAvailabilityQuery(ActivatorUtilities.CreateInstance<AvailabilityQuery>(provider), gate)));
            }
        }
    }

    /// <summary>Holds one search between its database read and its cache write.</summary>
    private sealed class SearchGate
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _armed;

        public TaskCompletionSource ReachedSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => ReachedSource.Task;

        public void Arm() => Interlocked.Exchange(ref _armed, 1);

        public void Release() => _release.TrySetResult();

        public async Task PassAsync()
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                ReachedSource.TrySetResult();
                await _release.Task;
            }
        }
    }

    private sealed class GatedAvailabilityQuery(IAvailabilityQuery inner, SearchGate gate) : IAvailabilityQuery
    {
        public async Task<IReadOnlyList<Room>> FindAvailableRoomsAsync(int hotelId, StayPeriod stay, CancellationToken cancellationToken)
        {
            var rooms = await inner.FindAvailableRoomsAsync(hotelId, stay, cancellationToken);
            await gate.PassAsync();
            return rooms;
        }
    }
}
