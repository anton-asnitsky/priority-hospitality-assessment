using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Loyalty.IntegrationTests;

/// <summary>
/// ADR 0014 section 3, row "Loyalty (F-71)", end to end through the real token validation: no token or a forged one
/// 401; a Guest reads only their own member (another guest's is 403); Staff read any member; only an Admin adjusts;
/// the export is the owner's or an Admin's. Also the request checks, <c>no-store</c> and anonymous probes.
/// </summary>
[Collection(LoyaltyTestGroup.Name)]
public sealed class AccessTests(LoyaltyFixture fixture) : IAsyncLifetime
{
    private readonly LoyaltyApiFactory _api = new(fixture);
    private readonly Guid _guest = Guid.CreateVersion7();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    private string Member => $"/api/loyalty/members/{_guest}";

    [Theory]
    [InlineData("/api/loyalty/tiers")]
    [InlineData("/api/loyalty/members/0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3")]
    [InlineData("/api/loyalty/members/0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3/ledger")]
    [InlineData("/api/loyalty/members/0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3/export")]
    public async Task Without_a_token_every_route_is_401_and_not_cached(string url)
    {
        using var client = _api.CreateClient();

        var response = await client.GetAsync(new Uri(url, UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    [Fact]
    public async Task Forged_tokens_are_401()
    {
        foreach (var token in new[]
        {
            TestTokens.Create("Guest", guestId: _guest, otherKey: true),
            TestTokens.Create("Guest", guestId: _guest, audience: "other"),
            TestTokens.Create("Guest", guestId: _guest, lifetime: TimeSpan.FromMinutes(-10)),
            TestTokens.WithoutSignature(),
            TestTokens.SignedWithThePublicKeyAsHmac(),
        })
        {
            using var client = _api.CreateClient().Authorize(token);
            (await client.GetAsync(new Uri(Member, UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task Concurrent_first_requests_wait_for_the_signing_key_instead_of_failing()
    {
        // F-63 finding P-4: while the first JWKS fetch was in flight, concurrent requests with a valid token got 401.
        await using var api = new LoyaltyApiFactory(fixture) { JwksDelay = TimeSpan.FromMilliseconds(300) };
        using var client = api.CreateClient().Authorize(TestTokens.Guest(_guest));

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.GetAsync(new Uri(Member, UriKind.Relative), Ct)));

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
    public async Task A_guest_reads_their_own_member_with_no_store()
    {
        using var client = _api.CreateClient().Authorize(TestTokens.Guest(_guest));

        var response = await client.GetAsync(new Uri(Member, UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("guestId").GetGuid().ShouldBe(_guest);
        body.GetProperty("pointsBalance").GetInt32().ShouldBe(0);
        body.GetProperty("tier").ValueKind.ShouldBe(JsonValueKind.Null);
        body.GetProperty("nextTier").GetProperty("tier").GetString().ShouldBe("Silver");
    }

    [Theory]
    [InlineData("")]
    [InlineData("/ledger")]
    [InlineData("/export")]
    public async Task Another_guest_gets_403(string suffix)
    {
        using var client = _api.CreateClient().Authorize(TestTokens.Guest(Guid.CreateVersion7()));

        var response = await client.GetAsync(new Uri(Member + suffix, UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("forbidden");
    }

    [Fact]
    public async Task A_guest_token_without_a_guest_id_reads_nobody()
    {
        using var client = _api.CreateClient().Authorize(TestTokens.Create("Guest"));

        (await client.GetAsync(new Uri(Member, UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Staff_read_any_member_and_ledger_but_not_the_export()
    {
        using var client = _api.CreateClient().Authorize(TestTokens.Staff());

        (await client.GetAsync(new Uri(Member, UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync(new Uri(Member + "/ledger", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync(new Uri(Member + "/export", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Only_an_admin_adjusts()
    {
        foreach (var token in new[] { TestTokens.Guest(_guest), TestTokens.Staff() })
        {
            using var client = _api.CreateClient().Authorize(token);
            var refused = await client.PostAsJsonAsync(new Uri(Member + "/adjustments", UriKind.Relative), new { points = 100, reason = "Goodwill" }, Ct);
            refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        using var admin = _api.CreateClient().Authorize(TestTokens.Admin());
        var response = await admin.PostAsJsonAsync(new Uri(Member + "/adjustments", UriKind.Relative), new { points = 100, reason = "Goodwill" }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("pointsBalance").GetInt32().ShouldBe(100);
    }

    [Theory]
    [InlineData("""{"points":0,"reason":"Goodwill"}""")]
    [InlineData("""{"points":1000001,"reason":"Goodwill"}""")]
    [InlineData("""{"points":10}""")]
    [InlineData("""{"points":10,"reason":"Because I said so"}""")]
    [InlineData("""{"reason":"Goodwill"}""")]
    public async Task Invalid_adjustments_are_400(string body)
    {
        using var admin = _api.CreateClient().Authorize(TestTokens.Admin());

        var response = await admin.PostAsync(
            new Uri(Member + "/adjustments", UriKind.Relative), new StringContent(body, System.Text.Encoding.UTF8, "application/json"), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("validation_failed");
    }

    [Fact]
    public async Task A_debit_below_zero_is_409()
    {
        using var admin = _api.CreateClient().Authorize(TestTokens.Admin());

        var response = await admin.PostAsJsonAsync(new Uri(Member + "/adjustments", UriKind.Relative), new { points = -1, reason = "Correction" }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("insufficient_points");
    }

    [Theory]
    [InlineData("/api/loyalty/members/not-a-guid")]
    [InlineData("/api/loyalty/members/00000000-0000-0000-0000-000000000000")]
    public async Task Malformed_guest_ids_are_400(string url)
    {
        using var client = _api.CreateClient().Authorize(TestTokens.Staff());

        (await client.GetAsync(new Uri(url, UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?page=10001")]
    [InlineData("?pageSize=0")]
    [InlineData("?pageSize=101")]
    public async Task Ledger_paging_out_of_range_is_400(string query)
    {
        using var client = _api.CreateClient().Authorize(TestTokens.Staff());

        (await client.GetAsync(new Uri(Member + "/ledger" + query, UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tiers_are_the_seeded_rules()
    {
        using var client = _api.CreateClient().Authorize(TestTokens.Guest(_guest));

        var tiers = await client.GetFromJsonAsync<JsonElement>(new Uri("/api/loyalty/tiers", UriKind.Relative), Ct);

        tiers.EnumerateArray().Select(t => (t.GetProperty("tier").GetString(), t.GetProperty("minPoints").GetInt32()))
            .ShouldBe([("Silver", 5000), ("Gold", 10000), ("Platinum", 25000)]);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Probes_are_anonymous(string url)
    {
        using var client = _api.CreateClient();

        (await client.GetAsync(new Uri(url, UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
