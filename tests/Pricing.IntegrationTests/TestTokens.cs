using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Pricing.IntegrationTests;

/// <summary>
/// Tokens as booking-api's issuer signs them (ES256): booking-api's own token for pricing-api (audience <c>pricing-api</c>,
/// scope <c>prices.member</c>), user tokens (audience <c>priority-hospitality-api</c>, never accepted here) and forgeries.
/// </summary>
public static class TestTokens
{
    public const string Issuer = "priority-hospitality-mock-issuer";
    public const string UserAudience = "priority-hospitality-api";
    public const string ServiceAudience = "pricing-api";

    private static readonly ECDsaSecurityKey Key = new(ECDsa.Create(ECCurve.NamedCurves.nistP256)) { KeyId = "test-issuer-key" };
    private static readonly string[] StaffHotels = ["1"];
    private static readonly ECDsaSecurityKey OtherKey = new(ECDsa.Create(ECCurve.NamedCurves.nistP256)) { KeyId = "test-issuer-key" };

    public static string Jwks { get; } = System.Text.Json.JsonSerializer.Serialize(new
    {
        keys = new[] { JsonWebKeyConverter.ConvertFromECDsaSecurityKey(Key) }
            .Select(k => new { kty = k.Kty, crv = k.Crv, x = k.X, y = k.Y, kid = k.Kid, use = "sig", alg = "ES256" }),
    });

    /// <summary>booking-api's token for member prices (<c>PricingServiceToken</c>).</summary>
    public static string Service(string scope = "prices.member", string audience = ServiceAudience, bool otherKey = false, TimeSpan? lifetime = null) =>
        Create(new Dictionary<string, object>
        {
            ["sub"] = "client:booking-api",
            ["client_id"] = "booking-api",
            ["scope"] = scope,
        }, audience, otherKey, lifetime);

    public static string Guest(Guid guestId) =>
        Create(new Dictionary<string, object> { ["sub"] = Guid.CreateVersion7().ToString(), ["role"] = "Guest", ["guest_id"] = guestId.ToString() }, UserAudience);

    public static string Staff() =>
        Create(new Dictionary<string, object> { ["sub"] = Guid.CreateVersion7().ToString(), ["role"] = "Staff", ["hotel_ids"] = StaffHotels }, UserAudience);

    public static HttpClient Authorize(this HttpClient client, string token)
    {
        ArgumentNullException.ThrowIfNull(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static string Create(Dictionary<string, object> claims, string audience, bool otherKey = false, TimeSpan? lifetime = null)
    {
        claims["jti"] = Guid.NewGuid().ToString("N");
        var now = DateTime.UtcNow;
        var expires = now + (lifetime ?? TimeSpan.FromMinutes(5));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = expires < now ? expires.AddMinutes(-5) : now,
            NotBefore = expires < now ? expires.AddMinutes(-5) : now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(otherKey ? OtherKey : Key, SecurityAlgorithms.EcdsaSha256),
        });
    }
}
