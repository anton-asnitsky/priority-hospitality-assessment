using Booking.Api.Auth;
using Booking.Infrastructure.Pricing;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Booking.Api.Internal;

/// <summary>
/// booking-api's token for its own calls to pricing-api (F-71, ADR 0014 section 6): signed here with the issuer key, so
/// no client secret is involved. <c>aud</c> <c>pricing-api</c> (refused by booking-api's own APIs, which accept only the
/// user and <c>booking-internal</c> audiences), <c>sub</c> <c>client:booking-api</c>, scope <c>prices.member</c>, five
/// minutes. Reused until one minute before it expires.
/// </summary>
public sealed class PricingServiceToken(IOptions<JwtOptions> jwt, JwtSigningKey signingKey, TimeProvider time) : IPricingServiceToken
{
    public const string Audience = "pricing-api";
    public const string ClientId = "booking-api";
    public const string Scope = "prices.member";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RenewBefore = TimeSpan.FromMinutes(1);

    private volatile Issued? _current;

    public string GetToken()
    {
        var now = time.GetUtcNow();
        if (_current is { } current && current.ExpiresAt - RenewBefore > now)
        {
            return current.Token;
        }

        var issuedAt = now.UtcDateTime;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Value.Issuer,
            Audience = Audience,
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = $"client:{ClientId}",
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N"),
                [ServiceClaims.ClientId] = ClientId,
                [ServiceClaims.Scope] = Scope,
            },
            IssuedAt = issuedAt,
            NotBefore = issuedAt,
            Expires = issuedAt + Lifetime,
            SigningCredentials = signingKey.SigningCredentials,
        });
        _current = new Issued(token, now + Lifetime);
        return token;
    }

    private sealed record Issued(string Token, DateTimeOffset ExpiresAt);
}
