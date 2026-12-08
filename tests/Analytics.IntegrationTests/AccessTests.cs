using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Analytics.IntegrationTests;

/// <summary>
/// ADR 0014 section 3, row "Analytics (F-68)", end to end through the real token validation: no token 401, a forged,
/// expired or wrong-audience token 401, Guest 403, Staff only their hotel, Admin every hotel. Also the parameter
/// checks, <c>no-store</c> and anonymous probes.
/// </summary>
[Collection(AnalyticsTestGroup.Name)]
public sealed class AccessTests(AnalyticsFixture fixture) : IAsyncLifetime
{
    private const string Range = "from=2027-03-01&to=2027-03-07";
    private static readonly string[] MalformedHotel = ["1x"];
    private static readonly string[] NegativeHotel = ["1", "-2"];
    private static readonly string[] TwoRoles = ["Staff", "Admin"];
    private readonly AnalyticsApiFactory _api = new(fixture);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    public static TheoryData<string> Reports() => new()
    {
        $"/api/analytics/occupancy?{Range}",
        $"/api/analytics/bookings/trend?{Range}",
        $"/api/analytics/revenue?{Range}",
    };

    [Theory]
    [MemberData(nameof(Reports))]
    public async Task Without_a_token_every_report_is_401(string url)
    {
        using var client = _api.CreateClient();

        (await client.GetAsync(new Uri(url, UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [MemberData(nameof(Reports))]
    public async Task Guests_get_403(string url)
    {
        using var client = _api.CreateClient().Authorize(TestTokens.Guest());

        (await client.GetAsync(new Uri(url, UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [MemberData(nameof(Reports))]
    public async Task Staff_read_their_hotel_with_no_store(string url)
    {
        using var client = _api.CreateClient().Authorize(TestTokens.Staff(1));

        var response = await client.GetAsync(new Uri(url, UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    [Theory]
    [InlineData("/api/analytics/occupancy?hotelId=2&" + Range)]
    [InlineData("/api/analytics/bookings/trend?hotelId=2&" + Range)]
    [InlineData("/api/analytics/revenue?hotelId=2&" + Range)]
    public async Task Staff_of_one_hotel_cannot_read_another(string url)
    {
        using var client = _api.CreateClient().Authorize(TestTokens.Staff(1));

        var response = await client.GetAsync(new Uri(url, UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("forbidden");
    }

    [Fact]
    public async Task Staff_with_hotel_ids_read_exactly_those_hotels()
    {
        using var client = _api.CreateClient().Authorize(TestTokens.Staff(2));

        (await client.GetAsync(new Uri($"/api/analytics/occupancy?hotelId=2&{Range}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync(new Uri($"/api/analytics/occupancy?hotelId=1&{Range}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task F72_staff_without_hotel_ids_read_nothing_and_staff_default_to_their_first_hotel()
    {
        using var none = _api.CreateClient().Authorize(TestTokens.Staff());
        using var hotel2 = _api.CreateClient().Authorize(TestTokens.Staff(2));

        (await none.GetAsync(new Uri($"/api/analytics/occupancy?hotelId=1&{Range}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await none.GetAsync(new Uri($"/api/analytics/occupancy?{Range}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var defaulted = await hotel2.GetAsync(new Uri($"/api/analytics/occupancy?{Range}", UriKind.Relative), Ct);
        defaulted.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await defaulted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("hotelId").GetInt32().ShouldBe(2);
    }

    [Fact]
    public async Task Concurrent_first_requests_wait_for_the_signing_key_instead_of_failing()
    {
        // F-63 finding P-4: while the first JWKS fetch was in flight, concurrent requests with a valid token got 401.
        await using var api = new AnalyticsApiFactory(fixture) { JwksDelay = TimeSpan.FromMilliseconds(300) };
        using var client = api.CreateClient().Authorize(TestTokens.Admin());
        var url = new Uri($"/api/analytics/revenue?{Range}", UriKind.Relative);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.GetAsync(url, Ct)));

        try
        {
            responses.Select(r => r.StatusCode).ShouldAllBe(code => code == HttpStatusCode.OK);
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
    public async Task Admin_reads_any_hotel()
    {
        using var client = _api.CreateClient().Authorize(TestTokens.Admin());

        (await client.GetAsync(new Uri($"/api/analytics/revenue?hotelId=7&{Range}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("other key")]
    [InlineData("internal audience")]
    [InlineData("other issuer")]
    [InlineData("expired")]
    [InlineData("other token type")]
    [InlineData("alg none")]
    [InlineData("HS256 with the public key")]
    [InlineData("not a jwt")]
    public async Task Forged_expired_or_foreign_tokens_are_401(string kind)
    {
        // Made at run time, next to a control token that is accepted, so each case fails for its own reason.
        var token = kind switch
        {
            "other key" => TestTokens.Create("Admin", otherKey: true),
            "internal audience" => TestTokens.Create("Admin", audience: "booking-internal"),
            "other issuer" => TestTokens.Create("Admin", issuer: "someone-else"),
            "expired" => TestTokens.Create("Admin", lifetime: TimeSpan.FromMinutes(-5)),
            "other token type" => TestTokens.Create("Admin", tokenType: "at+jwt"),
            "alg none" => TestTokens.WithoutSignature(),
            "HS256 with the public key" => TestTokens.SignedWithThePublicKeyAsHmac(),
            _ => "not-a-jwt",
        };
        using var control = _api.CreateClient().Authorize(TestTokens.Admin());
        using var client = _api.CreateClient().Authorize(token);

        (await control.GetAsync(new Uri($"/api/analytics/occupancy?{Range}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync(new Uri($"/api/analytics/occupancy?{Range}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_token_in_the_query_string_is_ignored()
    {
        using var client = _api.CreateClient();

        var url = $"/api/analytics/occupancy?{Range}&access_token={Uri.EscapeDataString(TestTokens.Admin())}";
        (await client.GetAsync(new Uri(url, UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("malformed hotel")]
    [InlineData("negative hotel")]
    [InlineData("two roles")]
    public async Task A_malformed_hotel_claim_or_two_roles_read_nothing(string claims)
    {
        var token = claims switch
        {
            "malformed hotel" => TestTokens.Create("Staff", rawHotelIds: MalformedHotel),
            "negative hotel" => TestTokens.Create("Staff", rawHotelIds: NegativeHotel),
            _ => TestTokens.Create("Staff", rawRole: TwoRoles),
        };
        using var client = _api.CreateClient().Authorize(token);

        (await client.GetAsync(new Uri($"/api/analytics/occupancy?{Range}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [MemberData(nameof(Reports))]
    public async Task Refusals_are_not_cached_either(string url)
    {
        using var anonymous = _api.CreateClient();
        using var guest = _api.CreateClient().Authorize(TestTokens.Guest());

        (await anonymous.GetAsync(new Uri(url, UriKind.Relative), Ct)).Headers.CacheControl!.NoStore.ShouldBeTrue();
        (await guest.GetAsync(new Uri(url, UriKind.Relative), Ct)).Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    [Fact]
    public async Task Identity_headers_from_outside_are_ignored()
    {
        using var client = _api.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Role", "Admin");
        client.DefaultRequestHeaders.Add("X-User-Id", Guid.NewGuid().ToString());

        (await client.GetAsync(new Uri($"/api/analytics/occupancy?{Range}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("/api/analytics/occupancy?to=2027-03-07", "from", "required")]
    [InlineData("/api/analytics/occupancy?from=2027-3-1&to=2027-03-07", "from", "invalid_format")]
    [InlineData("/api/analytics/occupancy?from=2027-03-07&to=2027-03-01", "to", "range_invalid")]
    [InlineData("/api/analytics/occupancy?from=2027-01-01&to=2028-01-02", "to", "range_too_long")]
    [InlineData("/api/analytics/occupancy?hotelId=x&" + Range, "hotelId", "invalid_format")]
    [InlineData("/api/analytics/occupancy?hotelId=0&" + Range, "hotelId", "invalid_value")]
    [InlineData("/api/analytics/bookings/trend?interval=week&" + Range, "interval", "invalid_value")]
    [InlineData("/api/analytics/revenue?groupBy=guest&" + Range, "groupBy", "invalid_value")]
    public async Task Bad_parameters_are_400_with_a_stable_code(string url, string parameter, string code)
    {
        using var client = _api.CreateClient().Authorize(TestTokens.Admin());

        var response = await client.GetAsync(new Uri(url, UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("code").GetString().ShouldBe("validation_failed");
        problem.GetProperty("errorCodes").GetProperty(parameter)[0].GetString().ShouldBe(code);
    }

    [Fact]
    public async Task Probes_need_no_token()
    {
        using var client = _api.CreateClient();

        (await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Each_user_is_rate_limited()
    {
        await using var api = new AnalyticsApiFactory(fixture, settings: new Dictionary<string, string> { ["RateLimiting:Analytics:PermitLimit"] = "2" });
        using var limited = api.CreateClient().Authorize(TestTokens.Admin());
        using var other = api.CreateClient().Authorize(TestTokens.Admin());
        var url = new Uri($"/api/analytics/occupancy?{Range}", UriKind.Relative);

        for (var i = 0; i < 2; i++)
        {
            (await limited.GetAsync(url, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var rejected = await limited.GetAsync(url, Ct);
        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Headers.RetryAfter.ShouldNotBeNull();
        (await other.GetAsync(url, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
