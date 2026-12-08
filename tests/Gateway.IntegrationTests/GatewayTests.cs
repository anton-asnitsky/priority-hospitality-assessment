using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Gateway.IntegrationTests;

/// <summary>F-50 (B-02, ADR 0010 / 0016): routing allow-list, token pre-check, header hygiene, limits and CORS.</summary>
public sealed class GatewayTests : IAsyncLifetime
{
    private FakeUpstream _upstream = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _upstream = await FakeUpstream.StartAsync();

    public async ValueTask DisposeAsync() => await _upstream.DisposeAsync();

    [Fact]
    public async Task Anonymous_routes_reach_booking_api_with_the_client_address_and_a_correlation_id()
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();

        using var search = await client.GetAsync(new Uri("/api/rooms/availability?checkin=2027-01-10&checkout=2027-01-12", UriKind.Relative), Ct);
        using var token = await client.PostAsJsonAsync("/api/auth/token", new { username = "guest1", password = "x" }, Ct);
        using var hotels = await client.GetAsync(new Uri("/api/hotels", UriKind.Relative), Ct);

        search.StatusCode.ShouldBe(HttpStatusCode.OK);
        token.StatusCode.ShouldBe(HttpStatusCode.OK);
        hotels.StatusCode.ShouldBe(HttpStatusCode.OK);
        var forwarded = _upstream.Received.First();
        forwarded.PathAndQuery.ShouldBe("/api/rooms/availability?checkin=2027-01-10&checkout=2027-01-12");
        forwarded.Headers["X-Forwarded-For"].ShouldBe(GatewayFactory.PeerIp);
        forwarded.Headers["X-Correlation-ID"].ShouldBe(search.Headers.GetValues("X-Correlation-ID").Single());
        Guid.TryParse(forwarded.Headers["X-Correlation-ID"], out _).ShouldBeTrue();
    }

    [Theory]
    [InlineData("GET", "/api/bookings/0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d")]
    [InlineData("DELETE", "/api/bookings/0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d")]
    [InlineData("GET", "/api/audit-log")]
    [InlineData("GET", "/api/does-not-exist")]
    [InlineData("POST", "/api/rooms/availability")]
    public async Task Protected_routes_without_a_token_stop_at_the_gateway(string method, string path)
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));

        using var response = await client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldBe("Bearer");
        (await ProblemCodeAsync(response)).ShouldBe("unauthorized");
        _upstream.Received.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_valid_token_is_forwarded_unchanged()
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();
        var token = _upstream.Token(role: "Guest");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.GetAsync(new Uri("/api/guests/0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3/bookings", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        _upstream.Received.Single().Headers["Authorization"].ShouldBe($"Bearer {token}");
    }

    public static TheoryData<string> InvalidTokens()
    {
        // Built per call so each case can use the fixture's key through a fresh upstream (see the test).
        return ["wrong-key", "hs256", "expired", "wrong-audience", "garbage"];
    }

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task Invalid_tokens_are_rejected_before_booking_api(string kind)
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();
        var token = kind switch
        {
            "wrong-key" => _upstream.Token(key: FakeUpstream.NewKey()),
            "hs256" => _upstream.Token(key: new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)), algorithm: SecurityAlgorithms.HmacSha256),
            "expired" => _upstream.Token(expires: DateTime.UtcNow.AddMinutes(-5)),
            "wrong-audience" => _upstream.Token(audience: "booking-internal"),
            _ => "not-a-jwt",
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.GetAsync(new Uri("/api/audit-log", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldContain("invalid_token");
        _upstream.Received.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_hub_takes_its_token_from_the_query_string_and_reaches_booking_api()
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();
        var token = _upstream.Token(role: "Guest");

        using var anonymous = await client.PostAsync(new Uri("/hubs/bookings/negotiate?negotiateVersion=1", UriKind.Relative), null, Ct);
        using var forged = await client.PostAsync(
            new Uri($"/hubs/bookings/negotiate?negotiateVersion=1&access_token={_upstream.Token(key: FakeUpstream.NewKey())}", UriKind.Relative), null, Ct);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        forged.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        _upstream.Received.ShouldBeEmpty();

        // F-66: a browser WebSocket cannot send headers, so the token rides in the query string, on /hubs/* only.
        using var negotiate = await client.PostAsync(new Uri($"/hubs/bookings/negotiate?negotiateVersion=1&access_token={token}", UriKind.Relative), null, Ct);
        negotiate.StatusCode.ShouldBe(HttpStatusCode.OK);
        _upstream.Received.Single().PathAndQuery.ShouldBe($"/hubs/bookings/negotiate?negotiateVersion=1&access_token={token}");
    }

    [Fact]
    public async Task The_api_never_takes_a_token_from_the_query_string()
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri($"/api/audit-log?access_token={_upstream.Token(role: "Admin")}", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        _upstream.Received.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_new_signing_key_is_picked_up_from_the_jwks()
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();
        using (var first = await SendWithTokenAsync(client, _upstream.Token()))
        {
            first.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        _upstream.RotateKey();
        await Task.Delay(TimeSpan.FromSeconds(1.2), Ct);

        using var afterRestart = await SendWithTokenAsync(client, _upstream.Token());
        afterRestart.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Concurrent_first_requests_wait_for_the_signing_key_instead_of_failing()
    {
        // F-63 finding P-4: while the first JWKS fetch was in flight, concurrent requests with a valid token got 401.
        _upstream.JwksDelay = TimeSpan.FromMilliseconds(300);
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();
        var token = _upstream.Token();

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => SendWithTokenAsync(client, token)));

        try
        {
            responses.Select(r => r.StatusCode).ShouldAllBe(code => code == HttpStatusCode.OK);
            _upstream.JwksFetches.ShouldBe(1);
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
    public async Task During_a_slow_key_fetch_forged_key_ids_get_401_and_known_keys_are_not_delayed()
    {
        // Security review of the P-4 fix: a forged kid now waits for the gate, but only while a fetch is in flight, at
        // most the jwks client's timeout, and a token with a known kid never waits for it.
        using var factory = new GatewayFactory(_upstream, GatewayFactory.Settings(("Jwt:KeyRefreshSeconds", 1)));
        using var client = factory.CreateClient();
        var valid = _upstream.Token();
        using (var first = await SendWithTokenAsync(client, valid))
        {
            first.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await Task.Delay(TimeSpan.FromSeconds(1.1), Ct);
        _upstream.JwksDelay = TimeSpan.FromSeconds(2);
        var forged = SendWithTokenAsync(client, _upstream.Token(key: FakeUpstream.NewKey()));
        await Task.Delay(TimeSpan.FromMilliseconds(200), Ct);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        using (var known = await SendWithTokenAsync(client, valid))
        {
            known.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(1));
        using var forgedResponse = await forged;
        forgedResponse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Forged_key_ids_cannot_flood_the_jwks()
    {
        // Each unknown kid may trigger a refetch, but at most once per Jwt:KeyRefreshSeconds.
        using var factory = new GatewayFactory(_upstream, GatewayFactory.Settings(("Jwt:KeyRefreshSeconds", 60)));
        using var client = factory.CreateClient();

        for (var i = 0; i < 20; i++)
        {
            using var response = await SendWithTokenAsync(client, _upstream.Token(key: FakeUpstream.NewKey()));
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        _upstream.JwksFetches.ShouldBeLessThanOrEqualTo(1);
    }

    [Fact]
    public async Task An_unreachable_jwks_is_a_401_not_an_error()
    {
        using var factory = new GatewayFactory(_upstream, GatewayFactory.Settings(("Jwt:JwksUrl", "http://127.0.0.1:9/.well-known/jwks.json")));
        using var client = factory.CreateClient();

        using var response = await SendWithTokenAsync(client, _upstream.Token());

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        _upstream.Received.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/internal/guests/1/contact")]
    [InlineData("/.well-known/jwks.json")]
    [InlineData("/health/ready")]
    [InlineData("/metrics")]
    [InlineData("/swagger/index.html")]
    public async Task Internal_paths_are_never_routed(string path)
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _upstream.Token(role: "Admin"));

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ProblemCodeAsync(response)).ShouldBe("not_found");
        _upstream.Received.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_gateway_answers_its_own_liveness()
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Client_identity_tracing_and_forwarding_headers_never_reach_booking_api()
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/rooms/availability", UriKind.Relative));
        request.Headers.Add("X-User-Id", "01a24f44-7e40-7d1f-b509-9d80c0bba6cc");
        request.Headers.Add("X-Role", "Admin");
        request.Headers.Add("traceparent", "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01");
        request.Headers.Add("baggage", "correlation.id=forged");
        request.Headers.Add("X-Forwarded-For", "203.0.113.9");
        request.Headers.Add("X-Forwarded-Host", "evil.example");

        using var response = await client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var headers = _upstream.Received.Single().Headers;
        headers.ShouldNotContainKey("X-User-Id");
        headers.ShouldNotContainKey("X-Role");
        headers.ShouldNotContainKey("X-Forwarded-Host");
        headers.TryGetValue("traceparent", out var traceparent);
        traceparent.ShouldNotBe("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01");
        // F-64: not even the trace id survives - the gateway starts a new root trace (ADR 0012 section 2).
        (traceparent ?? string.Empty).ShouldNotContain("4bf92f3577b34da6a3ce929d0e0e4736");
        headers.ShouldNotContainKey("baggage");
        // The peer is not a trusted proxy (none configured): its own address is used, the header is replaced.
        headers["X-Forwarded-For"].ShouldBe(GatewayFactory.PeerIp);
    }

    [Fact]
    public async Task Behind_the_trusted_proxy_the_browser_address_is_forwarded()
    {
        using var factory = new GatewayFactory(_upstream, GatewayFactory.Settings(("ForwardedHeaders:KnownProxies:0", GatewayFactory.PeerIp)));
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/rooms/availability", UriKind.Relative));
        request.Headers.Add("X-Forwarded-For", "203.0.113.50, 198.51.100.7");

        using var response = await client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        _upstream.Received.Single().Headers["X-Forwarded-For"].ShouldBe("198.51.100.7");
    }

    [Theory]
    [InlineData("caller-supplied-id-42", "caller-supplied-id-42")]
    [InlineData("bad id with spaces", null)]
    public async Task Correlation_ids_are_kept_when_valid_and_replaced_otherwise(string inbound, string? expected)
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/rooms/availability", UriKind.Relative));
        request.Headers.TryAddWithoutValidation("X-Correlation-ID", inbound);

        using var response = await client.SendAsync(request, Ct);

        var echoed = response.Headers.GetValues("X-Correlation-ID").Single();
        _upstream.Received.Single().Headers["X-Correlation-ID"].ShouldBe(echoed);
        if (expected is null)
        {
            echoed.ShouldNotBe(inbound);
            Guid.TryParse(echoed, out _).ShouldBeTrue();
        }
        else
        {
            echoed.ShouldBe(expected);
        }
    }

    [Fact]
    public async Task Api_answers_get_strict_headers_and_the_spa_keeps_its_own_csp()
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();

        using var api = await client.GetAsync(new Uri("/api/rooms/availability", UriKind.Relative), Ct);
        using var spa = await client.GetAsync(new Uri("/search?checkin=2027-01-10", UriKind.Relative), Ct);

        api.Headers.GetValues("Content-Security-Policy").Single().ShouldStartWith("default-src 'none'");
        api.Headers.GetValues("X-Content-Type-Options").Single().ShouldBe("nosniff");
        api.Headers.CacheControl!.NoStore.ShouldBeTrue();
        api.Headers.Contains("Server").ShouldBeFalse();
        spa.StatusCode.ShouldBe(HttpStatusCode.OK);
        spa.Headers.GetValues("Content-Security-Policy").Single().ShouldBe(FakeUpstream.SpaCsp);
        spa.Headers.GetValues("Referrer-Policy").Single().ShouldBe("no-referrer");
        spa.Headers.Contains("Server").ShouldBeFalse();
    }

    [Fact]
    public async Task Search_past_the_edge_limit_gets_429_with_retry_after()
    {
        using var factory = new GatewayFactory(_upstream, GatewayFactory.Settings(("RateLimiting:AvailabilitySearch:AnonymousPermitLimit", 2)));
        using var client = factory.CreateClient();
        var uri = new Uri("/api/rooms/availability", UriKind.Relative);
        for (var i = 0; i < 2; i++)
        {
            using var allowed = await client.GetAsync(uri, Ct);
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var rejected = await client.GetAsync(uri, Ct);

        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Headers.GetValues("Retry-After").Single().ShouldBe("60");
        (await ProblemCodeAsync(rejected)).ShouldBe("rate_limited");
        _upstream.Received.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Price_quotes_are_anonymous_and_reach_pricing_api()
    {
        // F-53: GET /api/prices/quote only; any other method or /api/prices path falls to the token-protected api route.
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();

        // pricing-api needs no user identity: a signed-in browser's token and cookies are not passed on.
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/prices/quote?roomType=Suite&checkin=2027-01-10&checkout=2027-01-12", UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _upstream.Token());
        request.Headers.Add("Cookie", "session=abc");
        using var quote = await client.SendAsync(request, Ct);
        using var post = await client.PostAsync(new Uri("/api/prices/quote", UriKind.Relative), null, Ct);
        using var other = await client.GetAsync(new Uri("/api/prices/rules", UriKind.Relative), Ct);

        quote.StatusCode.ShouldBe(HttpStatusCode.OK);
        _upstream.Received.Single().PathAndQuery.ShouldBe("/api/prices/quote?roomType=Suite&checkin=2027-01-10&checkout=2027-01-12");
        _upstream.Received.Single().Headers.ShouldNotContainKey("Authorization");
        _upstream.Received.Single().Headers.ShouldNotContainKey("Cookie");
        post.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        other.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Analytics_reads_need_a_token_and_reach_analytics_api_with_it()
    {
        // F-68: GET /api/analytics/** goes to analytics-api with the Authorization header (it re-validates the token and
        // checks the role); cookies are dropped. No token is 401 at the edge; other methods are not routed there.
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();
        using var anonymous = await client.GetAsync(new Uri("/api/analytics/occupancy?from=2027-03-01&to=2027-03-07", UriKind.Relative), Ct);
        _upstream.Received.ShouldBeEmpty();

        var token = _upstream.Token(role: "Staff");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/analytics/occupancy?from=2027-03-01&to=2027-03-07", UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("Cookie", "session=abc");
        using var read = await client.SendAsync(request, Ct);

        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        _upstream.Received.Single().PathAndQuery.ShouldBe("/api/analytics/occupancy?from=2027-03-01&to=2027-03-07");
        _upstream.Received.Single().Headers["Authorization"].ShouldBe($"Bearer {token}");
        _upstream.Received.Single().Headers.ShouldNotContainKey("Cookie");
    }

    [Fact]
    public async Task Quotes_past_the_edge_limit_get_429()
    {
        using var factory = new GatewayFactory(_upstream, GatewayFactory.Settings(("RateLimiting:PricingQuote:AnonymousPermitLimit", 2)));
        using var client = factory.CreateClient();
        var uri = new Uri("/api/prices/quote", UriKind.Relative);
        for (var i = 0; i < 2; i++)
        {
            using var allowed = await client.GetAsync(uri, Ct);
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var rejected = await client.GetAsync(uri, Ct);

        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await ProblemCodeAsync(rejected)).ShouldBe("rate_limited");
        _upstream.Received.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Sign_in_past_the_edge_limit_gets_429()
    {
        using var factory = new GatewayFactory(_upstream, GatewayFactory.Settings(("RateLimiting:AuthToken:PermitLimit", 1)));
        using var client = factory.CreateClient();
        using var allowed = await client.PostAsJsonAsync("/api/auth/token", new { username = "a", password = "b" }, Ct);

        using var rejected = await client.PostAsJsonAsync("/api/auth/token", new { username = "a", password = "b" }, Ct);

        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Headers.Contains("Retry-After").ShouldBeTrue();
    }

    [Fact]
    public async Task The_global_backstop_limits_every_route_but_not_liveness()
    {
        using var factory = new GatewayFactory(_upstream, GatewayFactory.Settings(("RateLimiting:Global:PermitLimit", 2)));
        using var client = factory.CreateClient();
        for (var i = 0; i < 2; i++)
        {
            using var allowed = await client.GetAsync(new Uri("/search", UriKind.Relative), Ct);
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var rejected = await client.GetAsync(new Uri("/", UriKind.Relative), Ct);
        using var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);

        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        live.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Requests_rejected_with_401_still_count_against_the_global_limit()
    {
        using var factory = new GatewayFactory(_upstream, GatewayFactory.Settings(("RateLimiting:Global:PermitLimit", 2)));
        using var client = factory.CreateClient();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            using var response = await client.GetAsync(new Uri("/api/audit-log", UriKind.Relative), Ct);
            statuses.Add(response.StatusCode);
        }

        statuses.ShouldBe([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests]);
        _upstream.Received.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/api%2Faudit-log")]
    [InlineData("/api%2faudit-log")]
    [InlineData("/health%2Fready")]
    [InlineData("/api%5Caudit-log")]
    [InlineData("/api//audit-log")]
    [InlineData("/search%2F..%2Finternal")]
    public async Task Paths_with_encoded_separators_or_empty_segments_are_rejected_before_routing(string path)
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ProblemCodeAsync(response)).ShouldBe("invalid_path");
        _upstream.Received.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_request_from_the_spa_proxy_that_would_loop_back_to_it_is_stopped()
    {
        using var factory = new GatewayFactory(_upstream);
        using var client = factory.CreateClient();

        using var looped = new HttpRequestMessage(HttpMethod.Get, new Uri("/search", UriKind.Relative));
        looped.Headers.Add("X-Edge-Hop", "frontend");
        using var loopedResponse = await client.SendAsync(looped, Ct);
        using var api = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/rooms/availability?checkin=2027-01-10&checkout=2027-01-12", UriKind.Relative));
        api.Headers.Add("X-Edge-Hop", "frontend");
        using var apiResponse = await client.SendAsync(api, Ct);

        loopedResponse.StatusCode.ShouldBe((HttpStatusCode)508);
        apiResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var forwarded = _upstream.Received.Single();
        forwarded.PathAndQuery.ShouldStartWith("/api/rooms/availability");
        forwarded.Headers.ShouldNotContainKey("X-Edge-Hop");
    }

    [Theory]
    [InlineData("EC", "P-256", "sig", "ES256", true)]
    [InlineData("EC", "P-256", null, null, true)]
    [InlineData("EC", "P-384", "sig", "ES384", false)]
    [InlineData("EC", "P-256", "enc", null, false)]
    [InlineData("EC", "P-256", "sig", "ES384", false)]
    [InlineData("RSA", null, "sig", "RS256", false)]
    [InlineData("oct", null, "sig", "HS256", false)]
    public void Only_p256_es256_signing_keys_are_taken_from_the_jwks(string kty, string? crv, string? use, string? alg, bool accepted) =>
        Gateway.Edge.SigningKeyCache.IsIssuerKey(new JsonWebKey { Kty = kty, Crv = crv, Use = use, Alg = alg }).ShouldBe(accepted);

    [Theory]
    [InlineData("http://localhost:5173", true)]
    [InlineData("https://evil.example", false)]
    public async Task Cors_answers_only_the_configured_dev_origin(string origin, bool allowed)
    {
        using var factory = new GatewayFactory(_upstream, GatewayFactory.Settings(("Cors:AllowedOrigins:0", "http://localhost:5173")));
        using var client = factory.CreateClient();
        using var preflight = new HttpRequestMessage(HttpMethod.Options, new Uri("/api/bookings", UriKind.Relative));
        preflight.Headers.Add("Origin", origin);
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");

        using var response = await client.SendAsync(preflight, Ct);

        response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values).ShouldBe(allowed);
        if (allowed)
        {
            values!.Single().ShouldBe(origin);
            response.Headers.Contains("Access-Control-Allow-Credentials").ShouldBeFalse();
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Without_configured_origins_there_is_no_cors(string? origin)
    {
        // Compose passes GATEWAY_CORS_ORIGIN through even when it is empty.
        using var factory = new GatewayFactory(_upstream, origin is null ? null : GatewayFactory.Settings(("Cors:AllowedOrigins:0", origin)));
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/rooms/availability", UriKind.Relative));
        request.Headers.Add("Origin", "http://localhost:5173");

        using var response = await client.SendAsync(request, Ct);

        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
    }

    [Theory]
    [InlineData("Cors:AllowedOrigins:0", "*")]
    [InlineData("Cors:AllowedOrigins:0", "http://localhost:5173/app")]
    [InlineData("ForwardedHeaders:KnownProxies:0", "frontend")]
    [InlineData("RateLimiting:Global:PermitLimit", "0")]
    [InlineData("Jwt:JwksUrl", "")]
    public async Task Invalid_settings_stop_startup(string key, string value)
    {
        using var factory = new GatewayFactory(_upstream, GatewayFactory.Settings((key, value)));

        Should.Throw<OptionsValidationException>(() => factory.CreateClient());
        await Task.CompletedTask;
    }

    private static async Task<HttpResponseMessage> SendWithTokenAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/audit-log", UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        problem.RootElement.TryGetProperty("traceId", out _).ShouldBeTrue();
        return problem.RootElement.GetProperty("code").GetString();
    }
}
