using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.IntegrationTests.Persistence;

namespace Booking.IntegrationTests.Api;

/// <summary>F-72: <c>GET /api/hotels</c> against PostgreSQL, as <c>booking_app</c>.</summary>
[Collection(PostgresTestGroup.Name)]
public sealed class HotelsEndpointTests(PostgresFixture database) : IDisposable
{
    private readonly BookingApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Anyone_lists_the_seeded_hotels_with_their_time_zones()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/api/hotels", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.ToString().ShouldBe("public, max-age=300");
        var hotels = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("hotels").EnumerateArray()
            .Select(h => (h.GetProperty("id").GetInt32(), h.GetProperty("name").GetString(), h.GetProperty("city").GetString(), h.GetProperty("timeZone").GetString()))
            .ToList();
        hotels.ShouldBe([(1, "Grand Hotel", "Tel Aviv", "Asia/Jerusalem"), (2, "Red Sea Resort", "Eilat", "Asia/Jerusalem")]);
    }
}
