using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Booking.Domain.Guests;
using Booking.Infrastructure.Persistence;
using Booking.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Booking.IntegrationTests.Internal;

/// <summary>
/// F-52 (ADR 0014 section 6, T-51): client-credentials service tokens and <c>GET /internal/guests/{id}/contact</c>;
/// F-53: <c>GET /internal/rooms</c>. User tokens never open <c>/internal/*</c>, and service tokens never open <c>/api/*</c>.
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class InternalApiTests(PostgresFixture database) : IDisposable
{
    internal const string NotificationSecret = "test-notification-secret";
    internal const string AnalyticsSecret = "test-analytics-secret";
    internal const string PricingSecret = "test-pricing-secret";

    private readonly ServiceAuthApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Client_credentials_grant_issues_a_short_lived_internal_token()
    {
        using var client = _factory.CreateClient();

        using var response = await RequestTokenAsync(client, "notification", NotificationSecret, scope: null);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("token_type").GetString().ShouldBe("Bearer");
        body.GetProperty("expires_in").GetInt32().ShouldBe(300);
        body.GetProperty("scope").GetString().ShouldBe("guests.contact");
        var jwt = new JsonWebToken(body.GetProperty("access_token").GetString());
        jwt.Audiences.ShouldBe(["booking-internal"]);
        jwt.Subject.ShouldBe("client:notification");
        jwt.GetClaim("client_id").Value.ShouldBe("notification");
        jwt.TryGetClaim("role", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("notification", "wrong-secret")]
    [InlineData("unknown-client", NotificationSecret)]
    [InlineData("disabled", "anything")]
    public async Task Wrong_or_unknown_client_is_invalid_client(string clientId, string secret)
    {
        using var client = _factory.CreateClient();

        using var response = await RequestTokenAsync(client, clientId, secret, scope: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ErrorAsync(response)).ShouldBe("invalid_client");
    }

    [Theory]
    [InlineData("password", "notification", NotificationSecret, null, "unsupported_grant_type")]
    [InlineData(null, "notification", NotificationSecret, null, "invalid_request")]
    [InlineData("client_credentials", "notification", null, null, "invalid_request")]
    [InlineData("client_credentials", "notification", NotificationSecret, "events.read", "invalid_scope")]
    [InlineData("client_credentials", "notification", NotificationSecret, "guests.contact admin", "invalid_scope")]
    public async Task Malformed_or_overreaching_requests_are_400(string? grantType, string clientId, string? secret, string? scope, string error)
    {
        using var client = _factory.CreateClient();
        var form = new Dictionary<string, string>(StringComparer.Ordinal) { ["client_id"] = clientId };
        Add(form, "grant_type", grantType);
        Add(form, "client_secret", secret);
        Add(form, "scope", scope);
        using var content = new FormUrlEncodedContent(form);

        using var response = await client.PostAsync(new Uri("/internal/auth/token", UriKind.Relative), content, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ErrorAsync(response)).ShouldBe(error);
    }

    [Fact]
    public async Task Contact_is_returned_to_a_client_with_the_guests_contact_scope()
    {
        using var client = await ServiceClientAsync("notification", NotificationSecret);

        using var response = await client.GetAsync(ContactUrl(SeedData.DemoGuest1Id), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var contact = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        contact.GetProperty("guestId").GetGuid().ShouldBe(SeedData.DemoGuest1Id);
        contact.GetProperty("email").GetString().ShouldBe("guest1@grandhotel.example");
        contact.GetProperty("firstName").GetString().ShouldBe("Avery");
        // Data minimisation (T-51): nothing beyond what an e-mail needs.
        contact.EnumerateObject().Select(p => p.Name).ShouldBe(["guestId", "email", "firstName"], ignoreOrder: true);
    }

    [Fact]
    public async Task Unknown_guest_is_404_guest_not_found()
    {
        using var client = await ServiceClientAsync("notification", NotificationSecret);

        using var response = await client.GetAsync(ContactUrl(Guid.CreateVersion7()), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("guest_not_found");
    }

    [Fact]
    public async Task Service_token_without_the_scope_is_403()
    {
        using var client = await ServiceClientAsync("analytics", AnalyticsSecret);

        using var response = await client.GetAsync(ContactUrl(SeedData.DemoGuest1Id), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("forbidden");
    }

    [Fact]
    public async Task Room_inventory_is_returned_to_a_client_with_the_rooms_read_scope()
    {
        using var client = await ServiceClientAsync("pricing", PricingSecret);

        using var response = await client.GetAsync(RoomsUrl, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.EnumerateObject().Select(p => p.Name).ShouldBe(["rooms"]);
        var rooms = body.GetProperty("rooms").EnumerateArray().ToList();
        rooms.Count.ShouldBe(SeedData.Rooms.Count);
        rooms.Select(r => r.GetProperty("roomId").GetInt32()).ShouldBe(SeedData.Rooms.Select(r => r.Id).Order());
        foreach (var (item, room) in rooms.Zip(SeedData.Rooms.OrderBy(r => r.Id)))
        {
            item.EnumerateObject().Select(p => p.Name).ShouldBe(["hotelId", "roomId", "roomNumber", "roomType", "status"], ignoreOrder: true);
            item.GetProperty("hotelId").GetInt32().ShouldBe(room.HotelId);
            item.GetProperty("roomNumber").GetString().ShouldBe(room.RoomNumber);
            item.GetProperty("roomType").GetString().ShouldBe(room.RoomType.ToString());
            item.GetProperty("status").GetString().ShouldBe(room.Status.ToString());
        }
    }

    [Theory]
    [InlineData("notification", NotificationSecret)]
    [InlineData("analytics", AnalyticsSecret)]
    public async Task Room_inventory_needs_the_rooms_read_scope(string clientId, string secret)
    {
        using var client = await ServiceClientAsync(clientId, secret);

        using var response = await client.GetAsync(RoomsUrl, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Pricing_client_cannot_read_guest_contacts()
    {
        using var client = await ServiceClientAsync("pricing", PricingSecret);

        using var response = await client.GetAsync(ContactUrl(SeedData.DemoGuest1Id), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("staff")]
    [InlineData("admin")]
    [InlineData("guest1")]
    public async Task User_tokens_never_open_internal_endpoints(string username)
    {
        using var client = await _factory.CreateClientAsAsync(username);

        using var response = await client.GetAsync(ContactUrl(SeedData.DemoGuest1Id), Ct);
        using var rooms = await client.GetAsync(RoomsUrl, Ct);

        rooms.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("unauthorized");
    }

    [Fact]
    public async Task Anonymous_call_is_401()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(ContactUrl(SeedData.DemoGuest1Id), Ct);
        using var rooms = await client.GetAsync(RoomsUrl, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldStartWith("Bearer");
        rooms.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Service_tokens_never_open_public_endpoints()
    {
        using var client = await ServiceClientAsync("notification", NotificationSecret);

        using var history = await client.GetAsync(new Uri($"/api/guests/{SeedData.DemoGuest1Id}/bookings", UriKind.Relative), Ct);
        using var booking = await client.PostAsJsonAsync(
            "/api/bookings", new { roomId = 9, checkIn = "2028-01-01", checkOut = "2028-01-02", guestId = SeedData.DemoGuest1Id }, Ct);

        history.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        booking.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_pricing_token_is_for_pricing_api_only_and_opens_nothing_here()
    {
        var token = _factory.Services.GetRequiredService<Booking.Infrastructure.Pricing.IPricingServiceToken>().GetToken();
        var jwt = new JsonWebToken(token);
        jwt.Audiences.ShouldBe(["pricing-api"]);
        jwt.Subject.ShouldBe("client:booking-api");
        jwt.GetClaim("scope").Value.ShouldBe("prices.member");
        jwt.TryGetClaim("role", out _).ShouldBeFalse();
        jwt.TryGetClaim("guest_id", out _).ShouldBeFalse();
        (jwt.ValidTo - jwt.IssuedAt).ShouldBe(TimeSpan.FromMinutes(5));
        _factory.Services.GetRequiredService<Booking.Infrastructure.Pricing.IPricingServiceToken>().GetToken().ShouldBe(token);

        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var history = await client.GetAsync(new Uri($"/api/guests/{SeedData.DemoGuest1Id}/bookings", UriKind.Relative), Ct);
        using var rooms = await client.GetAsync(new Uri("/internal/rooms", UriKind.Relative), Ct);

        history.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        rooms.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Contact_of_a_freshly_added_guest_is_current()
    {
        var id = Guid.CreateVersion7();
        await using (var owner = database.CreateMigratorContext())
        {
            owner.Guests.Add(Guest.Create(id, "Noa", "Internal", $"internal-{id:N}@grandhotel.example", "+1-202-555-0177"));
            await owner.SaveChangesAsync(Ct);
        }

        using var client = await ServiceClientAsync("notification", NotificationSecret);

        var contact = await client.GetFromJsonAsync<JsonElement>(ContactUrl(id), Ct);

        contact.GetProperty("email").GetString().ShouldBe($"internal-{id:N}@grandhotel.example");
        contact.GetProperty("firstName").GetString().ShouldBe("Noa");
    }

    [Fact]
    public async Task Token_requests_and_internal_calls_are_rate_limited()
    {
        using var limited = new ServiceAuthApiFactory(database, tokenPermits: 2, clientPermits: 2);
        using var anonymous = limited.CreateClient();
        using var first = await RequestTokenAsync(anonymous, "notification", NotificationSecret, scope: null);
        using var second = await RequestTokenAsync(anonymous, "notification", "wrong-secret", scope: null);
        using var third = await RequestTokenAsync(anonymous, "notification", NotificationSecret, scope: null);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        third.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        third.Headers.Contains("Retry-After").ShouldBeTrue();

        var token = (await first.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("access_token").GetString();
        using var client = limited.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            using var response = await client.GetAsync(ContactUrl(SeedData.DemoGuest1Id), Ct);
            statuses.Add(response.StatusCode);
        }

        statuses.ShouldBe([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests]);
    }

    private async Task<HttpClient> ServiceClientAsync(string clientId, string secret)
    {
        var client = _factory.CreateClient();
        using var response = await RequestTokenAsync(client, clientId, secret, scope: null);
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("access_token").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<HttpResponseMessage> RequestTokenAsync(HttpClient client, string clientId, string secret, string? scope)
    {
        var form = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId,
            ["client_secret"] = secret,
        };
        Add(form, "scope", scope);
        using var content = new FormUrlEncodedContent(form);
        return await client.PostAsync(new Uri("/internal/auth/token", UriKind.Relative), content, Ct);
    }

    private static void Add(Dictionary<string, string> form, string name, string? value)
    {
        if (value is not null)
        {
            form[name] = value;
        }
    }

    private static async Task<string?> ErrorAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("error").GetString();

    private static Uri RoomsUrl { get; } = new("/internal/rooms", UriKind.Relative);

    private static Uri ContactUrl(Guid guestId) => new($"/internal/guests/{guestId}/contact", UriKind.Relative);

    internal static string Sha256(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    /// <summary>
    /// Clients: <c>notification</c> (guests.contact), <c>pricing</c> (rooms.read), <c>analytics</c> (events.read only) and
    /// <c>disabled</c> (no secret).
    /// </summary>
    private sealed class ServiceAuthApiFactory(PostgresFixture database, int tokenPermits = 1_000, int clientPermits = 1_000)
        : BookingApiFactory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("ServiceAuth:TokenPermitLimit", tokenPermits.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("ServiceAuth:ClientPermitLimit", clientPermits.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("ServiceAuth:Clients:notification:SecretSha256", Sha256(NotificationSecret));
            builder.UseSetting("ServiceAuth:Clients:notification:Scopes:0", "guests.contact");
            builder.UseSetting("ServiceAuth:Clients:pricing:SecretSha256", Sha256(PricingSecret));
            builder.UseSetting("ServiceAuth:Clients:pricing:Scopes:0", "rooms.read");
            builder.UseSetting("ServiceAuth:Clients:analytics:SecretSha256", Sha256(AnalyticsSecret));
            builder.UseSetting("ServiceAuth:Clients:analytics:Scopes:0", "events.read");
            builder.UseSetting("ServiceAuth:Clients:disabled:Scopes:0", "guests.contact");
        }
    }
}
