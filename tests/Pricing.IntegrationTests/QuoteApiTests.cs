using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Pricing.IntegrationTests;

/// <summary>F-53 <c>GET /api/prices/quote</c> without the occupancy rule: base rate, seasons, validation, limits, headers.</summary>
[Collection(PricingTestGroup.Name)]
public sealed class QuoteApiTests(PricingFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_default_settings_every_night_costs_100_dollars()
    {
        using var factory = new PricingApiFactory(fixture);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(Quote("roomType=Deluxe&checkin=2027-07-30&checkout=2027-08-02"), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        response.Headers.GetValues("X-Content-Type-Options").Single().ShouldBe("nosniff");
        var quote = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        quote.EnumerateObject().Select(p => p.Name).ShouldBe(
            ["hotelId", "roomType", "checkIn", "checkOut", "currency", "nights", "total", "source"], ignoreOrder: true);
        quote.GetProperty("hotelId").GetInt32().ShouldBe(1);
        quote.GetProperty("roomType").GetString().ShouldBe("Deluxe");
        quote.GetProperty("currency").GetString().ShouldBe("USD");
        quote.GetProperty("source").GetString().ShouldBe("PricingService");
        quote.GetProperty("total").GetDecimal().ShouldBe(300m);
        var nights = quote.GetProperty("nights").EnumerateArray().ToList();
        nights.Select(n => n.GetProperty("date").GetString()).ShouldBe(["2027-07-30", "2027-07-31", "2027-08-01"]);
        nights.ShouldAllBe(n => n.GetProperty("rate").GetDecimal() == 100m && n.GetProperty("appliedRules").GetArrayLength() == 0);
    }

    [Fact]
    public async Task An_enabled_season_changes_only_its_nights()
    {
        using var factory = new PricingApiFactory(fixture, settings: new Dictionary<string, string> { ["Pricing:Seasons:0:Enabled"] = "true" });
        using var client = factory.CreateClient();

        var quote = await client.GetFromJsonAsync<JsonElement>(Quote("roomType=suite&checkin=2027-06-30&checkout=2027-07-02"), Ct);

        quote.GetProperty("roomType").GetString().ShouldBe("Suite");
        var nights = quote.GetProperty("nights").EnumerateArray().ToList();
        nights.Select(n => n.GetProperty("rate").GetDecimal()).ShouldBe([100m, 125m]);
        nights[1].GetProperty("appliedRules")[0].GetString().ShouldBe("season:summer");
        quote.GetProperty("total").GetDecimal().ShouldBe(225m);
    }

    [Theory]
    [InlineData("checkin=2027-01-01&checkout=2027-01-02", "roomType", "required")]
    [InlineData("roomType=Penthouse&checkin=2027-01-01&checkout=2027-01-02", "roomType", "invalid_value")]
    [InlineData("roomType=Suite&checkout=2027-01-02", "checkin", "required")]
    [InlineData("roomType=Suite&checkin=01/01/2027&checkout=2027-01-02", "checkin", "invalid_format")]
    [InlineData("roomType=Suite&checkin=2027-01-02&checkout=2027-01-02", "checkout", "checkout_after_checkin")]
    [InlineData("roomType=Suite&checkin=2027-01-01&checkout=2027-02-01", "checkout", "max_stay_exceeded")]
    [InlineData("hotelId=abc&roomType=Suite&checkin=2027-01-01&checkout=2027-01-02", "hotelId", "invalid_format")]
    [InlineData("hotelId=0&roomType=Suite&checkin=2027-01-01&checkout=2027-01-02", "hotelId", "invalid_value")]
    [InlineData("roomType=Suite&checkin=1999-12-31&checkout=2000-01-02", "checkin", "invalid_format")]
    public async Task Invalid_requests_are_400_validation_failed(string query, string field, string code)
    {
        using var factory = new PricingApiFactory(fixture);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(Quote(query), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("code").GetString().ShouldBe("validation_failed");
        problem.GetProperty("traceId").GetString().ShouldNotBeNullOrEmpty();
        problem.GetProperty("errors").GetProperty(field).GetArrayLength().ShouldBe(1);
        problem.GetProperty("errorCodes").GetProperty(field)[0].GetString().ShouldBe(code);
    }

    [Fact]
    public async Task Callers_past_the_limit_get_429()
    {
        using var factory = new PricingApiFactory(fixture, settings: new Dictionary<string, string> { ["RateLimiting:Quote:PermitLimit"] = "2" });
        using var client = factory.CreateClient();
        var uri = Quote("roomType=Standard&checkin=2027-01-01&checkout=2027-01-02");
        for (var i = 0; i < 2; i++)
        {
            using var allowed = await client.GetAsync(uri, Ct);
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var rejected = await client.GetAsync(uri, Ct);

        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Headers.RetryAfter.ShouldNotBeNull();
        (await rejected.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("rate_limited");
    }

    [Theory]
    [InlineData("caller-id-42", "caller-id-42")]
    [InlineData("bad id", null)]
    public async Task Correlation_ids_are_echoed_when_valid(string inbound, string? expected)
    {
        using var factory = new PricingApiFactory(fixture);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, Quote("roomType=Standard&checkin=2027-01-01&checkout=2027-01-02"));
        request.Headers.TryAddWithoutValidation("X-Correlation-ID", inbound);

        using var response = await client.SendAsync(request, Ct);

        var echoed = response.Headers.GetValues("X-Correlation-ID").Single();
        if (expected is null)
        {
            echoed.ShouldNotBe(inbound);
            echoed.Length.ShouldBe(32);
        }
        else
        {
            echoed.ShouldBe(expected);
        }
    }

    [Fact]
    public async Task Health_reports_live_and_ready()
    {
        using var factory = new PricingApiFactory(fixture);
        using var client = factory.CreateClient();

        (await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("Pricing:BaseRate", "0")]
    [InlineData("Pricing:Seasons:0:Start", "7-1")]
    [InlineData("Pricing:Occupancy:Enabled", "true")]
    [InlineData("Pricing:Loyalty:Enabled", "true")]
    [InlineData("Pricing:Loyalty:Tiers:Diamond", "-20")]
    [InlineData("Pricing:Loyalty:Tiers:Gold", "5")]
    [InlineData("BookingApi:ClientSecret", "dev-only-pricing-client")]
    public void Invalid_settings_stop_startup(string key, string value)
    {
        using var factory = new PricingApiFactory(fixture, settings: new Dictionary<string, string> { [key] = value }, startHost: false);

        // The host is built but never started, so nothing races its disposal: the checks that run at start-up
        // (ValidateOnStart) are run here directly, and a check in the composition root throws while building.
        Should.Throw<Microsoft.Extensions.Options.OptionsValidationException>(
            () => factory.Services.GetRequiredService<Microsoft.Extensions.Options.IStartupValidator>().Validate());
    }

    [Fact]
    public void Valid_settings_pass_the_start_up_checks()
    {
        using var factory = new PricingApiFactory(fixture, startHost: false);

        Should.NotThrow(() => factory.Services.GetRequiredService<Microsoft.Extensions.Options.IStartupValidator>().Validate());
    }

    internal static Uri Quote(string query) => new($"/api/prices/quote?{query}", UriKind.Relative);
}
