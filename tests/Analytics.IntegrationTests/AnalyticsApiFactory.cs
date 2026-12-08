using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Analytics.Api.Application;
using Analytics.Api.Domain;
using Analytics.Api.Infrastructure.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Analytics.IntegrationTests;

/// <summary>
/// analytics-api on the fixture's database. booking-api's JWKS is replaced by <see cref="TestTokens"/>' public key (the
/// real HTTP client, only its handler is a stub). <paramref name="messaging"/> also switches on the RabbitMQ consumer and
/// the inventory sync, with booking-api's rooms replaced by <see cref="FakeInventory"/>.
/// </summary>
public sealed class AnalyticsApiFactory(AnalyticsFixture fixture, bool messaging = false, IReadOnlyDictionary<string, string>? settings = null)
    : WebApplicationFactory<Program>
{
    public FakeInventory Inventory { get; } = new();

    /// <summary>How long the fake JWKS takes to answer (a slow booking-api, F-63 finding P-4).</summary>
    public TimeSpan JwksDelay { get; init; } = TimeSpan.Zero;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Production");
        builder.UseSetting("ConnectionStrings:AnalyticsDb", fixture.AppConnectionString);
        builder.UseSetting("Jwt:JwksUrl", "http://booking-api.test/.well-known/jwks.json");
        builder.ConfigureTestServices(services =>
            services.AddHttpClient(SigningKeyCache.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new JwksHandler(JwksDelay)));
        if (messaging)
        {
            builder.UseSetting("RabbitMq:Host", fixture.BrokerHost);
            builder.UseSetting("RabbitMq:Port", fixture.BrokerPort.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("RabbitMq:Username", "analytics");
            builder.UseSetting("RabbitMq:Password", AnalyticsFixture.AnalyticsBrokerPassword);
            builder.UseSetting("BookingApi:ClientSecret", "test-only-secret");
            builder.UseSetting("BookingApi:InventoryRetry", "00:00:01");
            builder.ConfigureTestServices(services => services.AddScoped<IRoomInventorySource>(_ => Inventory));
        }

        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
        {
            builder.UseSetting(key, value);
        }
    }

    /// <summary>Serves the test key set, as booking-api's <c>/.well-known/jwks.json</c> does.</summary>
    private sealed class JwksHandler(TimeSpan delay) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken);
            return request.RequestUri?.AbsolutePath == "/.well-known/jwks.json"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(TestTokens.Jwks, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }
}

/// <summary>User tokens as booking-api's mock issuer signs them (ES256, ADR 0014 section 2), and forgeries.</summary>
public static class TestTokens
{
    public const string Issuer = "priority-hospitality-mock-issuer";
    public const string Audience = "priority-hospitality-api";

    private static readonly ECDsaSecurityKey Key = new(ECDsa.Create(ECCurve.NamedCurves.nistP256)) { KeyId = "test-issuer-key" };
    private static readonly ECDsaSecurityKey OtherKey = new(ECDsa.Create(ECCurve.NamedCurves.nistP256)) { KeyId = "test-issuer-key" };

    public static string Jwks { get; } = System.Text.Json.JsonSerializer.Serialize(new
    {
        keys = new[] { JsonWebKeyConverter.ConvertFromECDsaSecurityKey(Key) }
            .Select(k => new { kty = k.Kty, crv = k.Crv, x = k.X, y = k.Y, kid = k.Kid, use = "sig", alg = "ES256" }),
    });

    public static string Admin() => Create("Admin");

    public static string Staff(params int[] hotelIds) => Create("Staff", hotelIds: hotelIds);

    public static string Guest() => Create("Guest", guestId: Guid.CreateVersion7());

    public static string Create(
        string role, int[]? hotelIds = null, Guid? guestId = null, string audience = Audience, string issuer = Issuer,
        bool otherKey = false, TimeSpan? lifetime = null, object? rawRole = null, object? rawHotelIds = null,
        string? tokenType = null, SigningCredentials? credentials = null)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = Guid.CreateVersion7().ToString(),
            ["role"] = rawRole ?? role,
            ["jti"] = Guid.NewGuid().ToString("N"),
        };
        if (hotelIds is { Length: > 0 })
        {
            claims["hotel_ids"] = hotelIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray();
        }

        if (rawHotelIds is not null)
        {
            claims["hotel_ids"] = rawHotelIds;
        }

        if (guestId is { } id)
        {
            claims["guest_id"] = id.ToString();
        }

        var now = DateTime.UtcNow;
        var expires = now + (lifetime ?? TimeSpan.FromMinutes(30));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = expires < now ? expires.AddMinutes(-5) : now,
            NotBefore = expires < now ? expires.AddMinutes(-5) : now,
            Expires = expires,
            TokenType = tokenType,
            SigningCredentials = credentials ?? new SigningCredentials(otherKey ? OtherKey : Key, SecurityAlgorithms.EcdsaSha256),
        });
    }

    /// <summary>An unsigned token (<c>alg: none</c>) with valid Admin claims.</summary>
    public static string WithoutSignature()
    {
        static string Encode(string json) => Base64UrlEncoder.Encode(System.Text.Encoding.UTF8.GetBytes(json));
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var payload = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["iss"] = Issuer,
            ["aud"] = Audience,
            ["sub"] = Guid.CreateVersion7().ToString(),
            ["role"] = "Admin",
            ["iat"] = now,
            ["nbf"] = now,
            ["exp"] = now + 1800,
        });
        return $"{Encode("{\"alg\":\"none\",\"typ\":\"JWT\"}")}.{Encode(payload)}.";
    }

    /// <summary>
    /// Algorithm confusion: an HS256 token whose HMAC key is the issuer's public JWK, the classic attack on validators
    /// that take the algorithm from the token.
    /// </summary>
    public static string SignedWithThePublicKeyAsHmac() => Create(
        "Admin",
        credentials: new SigningCredentials(
            new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(Jwks)) { KeyId = Key.KeyId }, SecurityAlgorithms.HmacSha256));

    public static HttpClient Authorize(this HttpClient client, string token)
    {
        ArgumentNullException.ThrowIfNull(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}

/// <summary>booking-api's /internal/rooms: the Grand Hotel's seed (4 rooms of each type), one Suite under maintenance.</summary>
public sealed class FakeInventory : IRoomInventorySource
{
    public Task<IReadOnlyList<InventoryRoom>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<InventoryRoom>>(
        [
            .. Enumerable.Range(1, 4).Select(id => new InventoryRoom(id, 1, "Standard", "Active")),
            .. Enumerable.Range(5, 4).Select(id => new InventoryRoom(id, 1, "Deluxe", "Active")),
            .. Enumerable.Range(9, 3).Select(id => new InventoryRoom(id, 1, "Suite", "Active")),
            new InventoryRoom(12, 1, "Suite", "Maintenance"),
        ]);
}
