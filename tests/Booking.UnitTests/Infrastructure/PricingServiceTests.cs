using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using Booking.Application.Pricing;
using Booking.Domain.Bookings;
using Booking.Domain.Rooms;
using Booking.Infrastructure.Pricing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.UnitTests.Infrastructure;

/// <summary>
/// F-53 / ADR 0008: booking-api's pricing-api client through the real DI wiring and resilience pipeline, with the
/// network replaced by a stub. Any failure becomes the static rate flagged <c>Fallback</c> (D-05), never an error.
/// </summary>
public sealed class PricingServiceTests
{
    private static readonly StayPeriod Stay = StayPeriod.Create(new(2027, 6, 30), new(2027, 7, 2)).Value;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_valid_quote_from_pricing_api_is_charged()
    {
        var stub = new StubPricingApi(_ => Json(QuoteJson()));
        await using var provider = Provider(stub);

        var quote = await Pricing(provider).QuoteAsync(1, RoomType.Deluxe, Stay, null, Ct);

        quote.ShouldBe(new PriceQuote(112.50m, 225.00m, "USD", PriceSource.PricingService));
        stub.Calls.ShouldBe(1);
        stub.LastUri!.PathAndQuery.ShouldBe("/api/prices/quote?checkin=2027-06-30&checkout=2027-07-02&roomType=Deluxe&hotelId=1");
    }

    [Fact]
    public async Task A_quote_for_a_guest_carries_the_guest_and_booking_apis_token()
    {
        var guest = Guid.Parse("0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3");
        var stub = new StubPricingApi(_ => Json(QuoteJson()));
        await using var provider = Provider(stub, new FixedToken("service-token"));

        await Pricing(provider).QuoteAsync(1, RoomType.Deluxe, Stay, guest, Ct);

        stub.LastUri!.Query.ShouldContain($"guestId={guest}");
        stub.LastAuthorization.ShouldBe("Bearer service-token");
    }

    [Fact]
    public async Task A_quote_without_a_guest_is_anonymous()
    {
        var stub = new StubPricingApi(_ => Json(QuoteJson()));
        await using var provider = Provider(stub, new FixedToken("service-token"));

        await Pricing(provider).QuoteAsync(1, RoomType.Deluxe, Stay, null, Ct);

        stub.LastUri!.Query.ShouldNotContain("guestId");
        stub.LastAuthorization.ShouldBeNull();
    }

    [Fact]
    public async Task Without_a_token_source_the_guest_is_left_out()
    {
        var stub = new StubPricingApi(_ => Json(QuoteJson()));
        await using var provider = Provider(stub);

        await Pricing(provider).QuoteAsync(1, RoomType.Deluxe, Stay, Guid.CreateVersion7(), Ct);

        stub.LastUri!.Query.ShouldNotContain("guestId");
        stub.LastAuthorization.ShouldBeNull();
    }

    [Fact]
    public async Task Without_a_base_url_the_static_rate_is_used_and_nothing_is_called()
    {
        await using var provider = new ServiceCollection().AddPricing(Configuration()).BuildServiceProvider();

        var quote = await Pricing(provider).QuoteAsync(1, RoomType.Suite, Stay, null, Ct);

        quote.ShouldBe(new PriceQuote(100m, 200m, "USD", PriceSource.Static));
    }

    [Theory]
    [InlineData("http://user:secret@pricing-api:8080")]
    [InlineData("ftp://pricing-api")]
    [InlineData("pricing-api:8080")]
    [InlineData("http://pricing-api:8080/?debug=1")]
    public void An_unsafe_base_url_fails_at_start(string url) =>
        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddPricing(Configuration(("PricingService:BaseUrl", url))));

    [Fact]
    public async Task A_transient_error_is_retried()
    {
        var stub = new StubPricingApi(call => call == 1 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Json(QuoteJson()));
        await using var provider = Provider(stub);

        var quote = await Pricing(provider).QuoteAsync(1, RoomType.Deluxe, Stay, null, Ct);

        quote.Source.ShouldBe(PriceSource.PricingService);
        stub.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task Persistent_errors_fall_back_to_the_static_rate_after_two_retries_and_are_counted()
    {
        var stub = new StubPricingApi(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        await using var provider = Provider(stub);
        using var fallbacks = new FallbackCounter();

        var quote = await Pricing(provider).QuoteAsync(1, RoomType.Deluxe, Stay, null, Ct);

        quote.ShouldBe(new PriceQuote(100m, 200m, "USD", PriceSource.Fallback));
        stub.Calls.ShouldBe(3);
        fallbacks.Reasons.ShouldBe(["error_status"]);
    }

    [Fact]
    public async Task An_unreachable_service_falls_back()
    {
        var stub = new StubPricingApi(_ => throw new HttpRequestException("connection refused"));
        await using var provider = Provider(stub);

        (await Pricing(provider).QuoteAsync(1, RoomType.Deluxe, Stay, null, Ct)).Source.ShouldBe(PriceSource.Fallback);
    }

    [Fact]
    public async Task A_slow_service_falls_back_within_the_total_timeout()
    {
        var stub = new StubPricingApi(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), token);
            return Json(QuoteJson());
        });
        await using var provider = Provider(stub);
        var started = TimeProvider.System.GetTimestamp();

        var quote = await Pricing(provider).QuoteAsync(1, RoomType.Deluxe, Stay, null, Ct);

        quote.Source.ShouldBe(PriceSource.Fallback);
        TimeProvider.System.GetElapsedTime(started).ShouldBeLessThan(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task The_circuit_opens_after_repeated_failures_and_stops_calling()
    {
        var stub = new StubPricingApi(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        await using var provider = Provider(stub);
        var pricing = Pricing(provider);
        for (var i = 0; i < 6; i++)
        {
            (await pricing.QuoteAsync(1, RoomType.Deluxe, Stay, null, Ct)).Source.ShouldBe(PriceSource.Fallback);
        }

        var calls = stub.Calls;
        using var fallbacks = new FallbackCounter();
        (await pricing.QuoteAsync(1, RoomType.Deluxe, Stay, null, Ct)).Source.ShouldBe(PriceSource.Fallback);

        calls.ShouldBeLessThan(18);
        stub.Calls.ShouldBe(calls);
        fallbacks.Reasons.ShouldBe(["circuit_open"]);
    }

    [Theory]
    [InlineData("currency", "\"EUR\"")]
    [InlineData("roomType", "\"Suite\"")]
    [InlineData("checkOut", "\"2027-07-03\"")]
    [InlineData("total", "1.00")]
    [InlineData("source", "\"Fallback\"")]
    [InlineData("nights", "[{\"date\":\"2027-06-30\",\"rate\":100.00,\"appliedRules\":[]}]")]
    [InlineData("nights", "[{\"date\":\"2027-06-30\",\"rate\":-5,\"appliedRules\":[]},{\"date\":\"2027-07-01\",\"rate\":230,\"appliedRules\":[]}]")]
    [InlineData("nights", "[{\"date\":\"2027-06-30\",\"rate\":100.00,\"appliedRules\":[]},{\"date\":\"2027-07-05\",\"rate\":125.00,\"appliedRules\":[]}]")]
    public async Task An_implausible_quote_is_not_charged(string field, string value)
    {
        var stub = new StubPricingApi(_ => Json(QuoteJson((field, value))));
        await using var provider = Provider(stub);
        using var fallbacks = new FallbackCounter();

        var quote = await Pricing(provider).QuoteAsync(1, RoomType.Deluxe, Stay, null, Ct);

        quote.Source.ShouldBe(PriceSource.Fallback);
        stub.Calls.ShouldBe(1);
        fallbacks.Reasons.ShouldBe(["invalid_quote"]);
    }

    [Fact]
    public async Task A_redirect_is_not_followed()
    {
        var stub = new StubPricingApi(_ =>
        {
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("http://attacker.example/api/prices/quote");
            return redirect;
        });
        await using var provider = Provider(stub);
        using var fallbacks = new FallbackCounter();

        var quote = await Pricing(provider).QuoteAsync(1, RoomType.Deluxe, Stay, null, Ct);

        quote.Source.ShouldBe(PriceSource.Fallback);
        stub.Calls.ShouldBe(1);
        stub.LastUri!.Host.ShouldBe("pricing-api");
        // Kiota returns no quote for a 3xx; the empty answer is rejected like any other implausible quote.
        fallbacks.Reasons.ShouldBe(["invalid_quote"]);
    }

    [Fact]
    public void Every_room_type_exists_in_the_pricing_contract() =>
        Enum.GetNames<RoomType>().ShouldBe(Enum.GetNames<Booking.Infrastructure.Pricing.Generated.Api.Prices.Quote.GetRoomTypeQueryParameterType>(), ignoreOrder: true);

    [Fact]
    public async Task A_cancelled_request_is_not_turned_into_a_fallback()
    {
        var stub = new StubPricingApi(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), token);
            return Json(QuoteJson());
        });
        await using var provider = Provider(stub);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cancel.CancelAfter(TimeSpan.FromMilliseconds(50));

        await Should.ThrowAsync<OperationCanceledException>(() => Pricing(provider).QuoteAsync(1, RoomType.Deluxe, Stay, null, cancel.Token));
    }

    private static IPricingProvider Pricing(ServiceProvider provider) => provider.GetRequiredService<IPricingProvider>();

    private static ServiceProvider Provider(StubPricingApi stub, IPricingServiceToken? token = null)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddPricing(Configuration(("PricingService:BaseUrl", "http://pricing-api:8080"), ("PricingService:BreakMinimumThroughput", "4")));
        if (token is not null)
        {
            services.AddSingleton(token);
        }

        services.AddHttpClient<PricingServiceClient>().ConfigurePrimaryHttpMessageHandler(() => stub);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value))).Build();

    private static string QuoteJson(params (string Field, string Value)[] overrides)
    {
        var fields = new Dictionary<string, string>
        {
            ["hotelId"] = "1",
            ["roomType"] = "\"Deluxe\"",
            ["checkIn"] = "\"2027-06-30\"",
            ["checkOut"] = "\"2027-07-02\"",
            ["currency"] = "\"USD\"",
            ["nights"] = "[{\"date\":\"2027-06-30\",\"rate\":100.00,\"appliedRules\":[]},{\"date\":\"2027-07-01\",\"rate\":125.00,\"appliedRules\":[\"season:summer\"]}]",
            ["total"] = "225.00",
            ["source"] = "\"PricingService\"",
        };
        foreach (var (field, value) in overrides)
        {
            fields[field] = value;
        }

        return "{" + string.Join(',', fields.Select(f => $"\"{f.Key}\":{f.Value}")) + "}";
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class StubPricingApi(Func<int, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        private int _calls;

        public StubPricingApi(Func<int, HttpResponseMessage> respond)
            : this((call, _) => Task.FromResult(respond(call)))
        {
        }

        public int Calls => Volatile.Read(ref _calls);

        public Uri? LastUri { get; private set; }

        public string? LastAuthorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            LastAuthorization = request.Headers.Authorization?.ToString();
            return respond(Interlocked.Increment(ref _calls), cancellationToken);
        }
    }

    private sealed class FixedToken(string value) : IPricingServiceToken
    {
        public string GetToken() => value;
    }

    /// <summary>Records <c>pricing_fallback_total</c> increments by reason while alive.</summary>
    private sealed class FallbackCounter : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly List<string> _reasons = [];

        public FallbackCounter()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument is { Name: "pricing_fallback_total", Meter.Name: PricingMetrics.MeterName })
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
            {
                foreach (var tag in tags)
                {
                    if (tag.Key == "reason")
                    {
                        lock (_reasons)
                        {
                            _reasons.Add((string)tag.Value!);
                        }
                    }
                }
            });
            _listener.Start();
        }

        public IReadOnlyList<string> Reasons
        {
            get
            {
                lock (_reasons)
                {
                    return [.. _reasons];
                }
            }
        }

        public void Dispose() => _listener.Dispose();
    }
}
