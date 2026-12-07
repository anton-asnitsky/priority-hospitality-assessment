using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Infrastructure.Idempotency;
using Booking.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.IntegrationTests.Bookings;

/// <summary>
/// F-52 / D-08: <c>Idempotency-Key</c> on <c>POST /api/bookings</c> (services.md 8.2). A retry with the same key and
/// body replays the first response, even when the retries race; another body under the key is a 422.
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class IdempotencyKeyTests(PostgresFixture database) : IDisposable
{
    private readonly BookingApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task A_retry_with_the_same_key_and_body_replays_the_first_booking()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var key = Guid.NewGuid();
        var body = new { roomId = 2, checkIn = D(55), checkOut = D(57) };

        using var first = await PostAsync(client, body, key);
        using var retry = await PostAsync(client, body, key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.Headers.Location.ShouldBe(first.Headers.Location);
        using var current = await client.GetAsync(first.Headers.Location, Ct);
        (await retry.Content.ReadAsStringAsync(Ct)).ShouldBe(await current.Content.ReadAsStringAsync(Ct), "the booking as stored");
        (await BookingsOfRoomAsync(2, D(55))).ShouldBe(1);
    }

    [Fact]
    public async Task A_replay_shows_the_booking_as_it_is_now()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var key = Guid.NewGuid();
        var body = new { roomId = 12, checkIn = D(55), checkOut = D(56) };
        using var first = await PostAsync(client, body, key);
        var id = (await first.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        using (var cancel = await client.DeleteAsync(new Uri($"/api/bookings/{id}", UriKind.Relative), Ct))
        {
            cancel.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        using var retry = await PostAsync(client, body, key);

        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        var replayed = await retry.Content.ReadFromJsonAsync<JsonElement>(Ct);
        replayed.GetProperty("id").GetGuid().ShouldBe(id);
        replayed.GetProperty("status").GetString().ShouldBe("Cancelled", "never a stale Confirmed");
    }

    [Fact]
    public async Task The_same_key_with_another_body_is_422()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var key = Guid.NewGuid();
        using var first = await PostAsync(client, new { roomId = 3, checkIn = D(58), checkOut = D(59) }, key);
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        using var other = await PostAsync(client, new { roomId = 3, checkIn = D(58), checkOut = D(60) }, key);

        other.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        other.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await other.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("code").GetString().ShouldBe("idempotency_key_reused");
        problem.GetProperty("type").GetString().ShouldBe("https://hotel-booking.example/problems/idempotency-key-reused");
        (await BookingsOfRoomAsync(3, D(58))).ShouldBe(1, "nothing was booked for the second body");
    }

    [Fact]
    public async Task Racing_retries_create_one_booking_and_all_get_it()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var key = Guid.NewGuid();
        var body = new { roomId = 4, checkIn = D(61), checkOut = D(63) };

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => PostAsync(client, body, key)));
        try
        {
            responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Created);
            var ids = await Task.WhenAll(responses.Select(async r => (await r.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid()));
            ids.Distinct().Count().ShouldBe(1);
            (await BookingsOfRoomAsync(4, D(61))).ShouldBe(1);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task Keys_are_per_user()
    {
        using var guest1 = await _factory.CreateClientAsAsync("guest1");
        using var guest2 = await _factory.CreateClientAsAsync("guest2");
        var key = Guid.NewGuid();

        using var first = await PostAsync(guest1, new { roomId = 5, checkIn = D(64), checkOut = D(65) }, key);
        using var second = await PostAsync(guest2, new { roomId = 5, checkIn = D(66), checkOut = D(67) }, key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.StatusCode.ShouldBe(HttpStatusCode.Created, "another user's key is never replayed or refused");
        (await second.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("checkIn").GetString().ShouldBe(D(66));
    }

    [Fact]
    public async Task An_expired_key_books_again_and_the_clean_up_removes_only_expired_keys()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var key = Guid.NewGuid();
        var body = new { roomId = 7, checkIn = D(68), checkOut = D(69) };
        using (var first = await PostAsync(client, body, key))
        {
            first.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        await ExpireAsync(key);

        using var later = await PostAsync(client, new { roomId = 7, checkIn = D(70), checkOut = D(71) }, key);
        later.StatusCode.ShouldBe(HttpStatusCode.Created, "after 24 h the key is free");

        var live = Guid.NewGuid();
        using (var other = await PostAsync(client, new { roomId = 7, checkIn = D(72), checkOut = D(73) }, live))
        {
            other.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        await ExpireAsync(key);

        var cleanup = _factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<IdempotencyKeyCleanup>().Single();
        (await cleanup.CleanUpAsync(Ct)).ShouldBeGreaterThanOrEqualTo(1);

        await using var check = database.CreateAppContext();
        (await check.IdempotencyKeys.AnyAsync(k => k.Key == key, Ct)).ShouldBeFalse();
        (await check.IdempotencyKeys.AnyAsync(k => k.Key == live, Ct)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("not-a-uuid", 8)]
    [InlineData("{6f9619ff-8b86-d011-b42d-00c04fc964ff}", 10)]
    [InlineData("6f9619ff8b86d011b42d00c04fc964ff", 11)]
    public async Task A_malformed_key_is_a_field_error(string key, int roomId)
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/bookings")
        {
            Content = JsonContent.Create(new { roomId, checkIn = D(74), checkOut = D(75) }),
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);

        using var response = await client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("errors").TryGetProperty("Idempotency-Key", out _).ShouldBeTrue();
        (await BookingsOfRoomAsync(roomId, D(74))).ShouldBe(0);
    }

    [Fact]
    public async Task The_stored_response_holds_no_personal_data()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var key = Guid.NewGuid();
        using var response = await PostAsync(client, new { roomId = 9, checkIn = D(76), checkOut = D(77) }, key);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        await using var context = database.CreateAppContext();
        var stored = await context.IdempotencyKeys.AsNoTracking().SingleAsync(k => k.Key == key, Ct);

        stored.ResponseBody.ShouldNotContain("@");
        stored.ResponseBody.ShouldNotContain("Avery");
        stored.RequestHash.ShouldMatch("^[0-9a-f]{64}$");
        stored.ExpiresAt.ShouldBe(stored.CreatedAt + IdempotencyStore.Lifetime);
    }

    private async Task ExpireAsync(Guid key)
    {
        var expired = DateTimeOffset.UtcNow.AddMinutes(-1);
        await using var context = database.CreateMigratorContext();
        await context.IdempotencyKeys.Where(k => k.Key == key).ExecuteUpdateAsync(
            set => set.SetProperty(k => k.ExpiresAt, expired).SetProperty(k => k.CreatedAt, expired - IdempotencyStore.Lifetime), Ct);
    }

    /// <summary>A date <paramref name="days"/> after today; 55..77 is used by no other test.</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, object body, Guid key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/bookings") { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key.ToString());
        return client.SendAsync(request, Ct);
    }

    private async Task<int> BookingsOfRoomAsync(int roomId, string checkIn)
    {
        var date = DateOnly.Parse(checkIn, CultureInfo.InvariantCulture);
        await using var context = database.CreateAppContext();
        return await context.Bookings.CountAsync(b => b.RoomId == roomId && b.CheckIn == date, Ct);
    }
}
