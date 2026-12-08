using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Web;
using Booking.Domain.Bookings;
using Booking.Infrastructure.Persistence;
using Booking.Infrastructure.Pricing;
using Booking.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.IntegrationTests.Bookings;

/// <summary>
/// F-53 (ADR 0008): with <c>PricingService:BaseUrl</c> set, search, create and change are priced by pricing-api
/// (stubbed at the HTTP layer, so the generated client, the resilience pipeline and the mapping all run), and the
/// booking records <c>PriceSource</c>. When pricing-api fails the booking still succeeds at $100/night (D-05).
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class PricingServiceIntegrationTests(PostgresFixture database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Search_create_and_change_use_the_pricing_api_quote()
    {
        var pricing = new StubPricingApi(nightlyRate: 150m);
        using var api = new PricingApiFactory(database, pricing);
        using var client = await api.CreateClientAsAsync("guest1");
        client.DefaultRequestHeaders.Add("X-Correlation-ID", "f53-pricing");

        using var search = await client.GetAsync(new Uri($"/api/rooms/availability?checkin={D(425)}&checkout={D(427)}", UriKind.Relative), Ct);
        search.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rooms = (await search.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("rooms").EnumerateArray().ToList();
        rooms.ShouldNotBeEmpty();
        rooms.ShouldAllBe(room => room.GetProperty("nightlyRate").GetDecimal() == 150m && room.GetProperty("totalPrice").GetDecimal() == 300m);
        // One quote per room type in the result, not per room; search prices are public (no guest, no token, F-71).
        pricing.Requests.Count.ShouldBe(rooms.Select(r => r.GetProperty("roomType").GetString()).Distinct().Count());
        pricing.Requests.ShouldAllBe(r => r.Authorization == null && !r.Query.Contains("guestId"));

        using var created = await client.PostAsJsonAsync("/api/bookings", new { roomId = 6, checkIn = D(430), checkOut = D(433) }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var booking = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        booking.GetProperty("totalAmount").GetRawText().ShouldBe("450.00");
        var id = booking.GetProperty("id").GetGuid();
        var quoted = pricing.Requests.Last();
        var query = HttpUtility.ParseQueryString(quoted.Query);
        query.AllKeys.ShouldBe(["checkin", "checkout", "guestId", "roomType", "hotelId"], ignoreOrder: true);
        (query["checkin"], query["checkout"], query["roomType"], query["hotelId"]).ShouldBe((D(430), D(433), "Deluxe", "1"));
        // F-71: the booking's guest, with booking-api's own token for pricing-api, never the user's token.
        query["guestId"].ShouldBe(SeedData.DemoGuest1Id.ToString());
        quoted.CorrelationId.ShouldBe("f53-pricing");
        quoted.Authorization.ShouldNotBeNull().ShouldStartWith("Bearer ");
        var token = new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(quoted.Authorization["Bearer ".Length..]);
        token.Audiences.ShouldBe(["pricing-api"]);
        token.Subject.ShouldBe("client:booking-api");
        token.GetClaim("scope").Value.ShouldBe("prices.member");

        using var changed = await client.PutAsJsonAsync($"/api/bookings/{id}", new { roomId = 6, checkIn = D(430), checkOut = D(434) }, Ct);
        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await changed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("totalAmount").GetRawText().ShouldBe("600.00");
        HttpUtility.ParseQueryString(pricing.Requests.Last().Query)["guestId"].ShouldBe(SeedData.DemoGuest1Id.ToString());

        await using var context = database.CreateAppContext();
        var stored = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        stored.TotalAmount.ShouldBe(600m);
        stored.PriceSource.ShouldBe(PriceSource.PricingService);
    }

    [Fact]
    public async Task When_pricing_api_fails_the_booking_is_made_at_the_static_rate_and_flagged()
    {
        var pricing = new StubPricingApi(nightlyRate: 150m) { Status = HttpStatusCode.InternalServerError };
        using var api = new PricingApiFactory(database, pricing);
        using var client = await api.CreateClientAsAsync("guest1");

        using var created = await client.PostAsJsonAsync("/api/bookings", new { roomId = 7, checkIn = D(430), checkOut = D(432) }, Ct);

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var booking = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        booking.GetProperty("totalAmount").GetRawText().ShouldBe("200.00");
        pricing.Requests.Count.ShouldBe(3, "one attempt and two retries");
        await using var context = database.CreateAppContext();
        var stored = await context.Bookings.AsNoTracking().SingleAsync(b => b.Id == booking.GetProperty("id").GetGuid(), Ct);
        stored.PriceSource.ShouldBe(PriceSource.Fallback);
    }

    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed class PricingApiFactory(PostgresFixture database, StubPricingApi pricing) : BookingApiFactory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("PricingService:BaseUrl", "http://pricing-api:8080");
            builder.ConfigureTestServices(services =>
                services.AddHttpClient<PricingServiceClient>().ConfigurePrimaryHttpMessageHandler(() => pricing));
        }
    }

    private sealed record QuoteRequest(string Query, string? CorrelationId, string? Authorization);

    /// <summary>pricing-api at a flat rate per night, answering exactly the asked stay (the real contract's shape).</summary>
    private sealed class StubPricingApi(decimal nightlyRate) : HttpMessageHandler
    {
        public ConcurrentQueue<QuoteRequest> Requests { get; } = new();

        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            Requests.Enqueue(new QuoteRequest(
                uri.Query.TrimStart('?'),
                request.Headers.TryGetValues("X-Correlation-ID", out var ids) ? ids.Single() : null,
                request.Headers.Authorization?.ToString()));
            if (Status != HttpStatusCode.OK || uri.AbsolutePath != "/api/prices/quote")
            {
                return Task.FromResult(new HttpResponseMessage(Status == HttpStatusCode.OK ? HttpStatusCode.NotFound : Status));
            }

            var query = HttpUtility.ParseQueryString(uri.Query);
            var checkIn = DateOnly.ParseExact(query["checkin"]!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var checkOut = DateOnly.ParseExact(query["checkout"]!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var nights = Enumerable.Range(0, checkOut.DayNumber - checkIn.DayNumber)
                .Select(i => new { date = checkIn.AddDays(i), rate = nightlyRate, appliedRules = Array.Empty<string>() })
                .ToList();
            var body = JsonSerializer.Serialize(new
            {
                hotelId = int.Parse(query["hotelId"]!, CultureInfo.InvariantCulture),
                roomType = query["roomType"],
                checkIn,
                checkOut,
                currency = "USD",
                nights,
                total = nightlyRate * nights.Count,
                source = "PricingService",
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
