using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Pricing.Api.Infrastructure.Auth;

/// <summary>
/// <c>Jwt:*</c> (F-71): booking-api's own token for pricing-api (<see cref="PricingAuth.ServiceAudience"/>), validated with the public
/// key from booking-api's JWKS. User tokens (another audience) are refused, and the gateway strips <c>Authorization</c>
/// on the public quote route anyway. Off without <see cref="JwksUrl"/>: then every quote is anonymous.
/// </summary>
public sealed class JwtValidationOptions
{
    public const string SectionName = "Jwt";

    [Required]
    public string Issuer { get; set; } = string.Empty;

    /// <summary>Internal URL of booking-api's <c>/.well-known/jwks.json</c> (never routed publicly); empty = no tokens.</summary>
    [Url]
    public string? JwksUrl { get; set; }

    /// <summary>Shortest time between two key fetches, also when a token names an unknown key id.</summary>
    [Range(1, 3_600)]
    public int KeyRefreshSeconds { get; set; } = 30;

    public bool Enabled => !string.IsNullOrWhiteSpace(JwksUrl);
}

/// <summary>
/// Who may ask for a member's price (services.md 6.2). <c>GET /api/prices/quote</c> stays anonymous; a token only
/// decides whether <c>guestId</c> counts: booking-api's service token with scope <c>prices.member</c>, sent east-west
/// when it prices a guest's booking. Anything else (no token, an invalid one, a user token) is quoted without the tier,
/// the same answer as without <c>guestId</c>, so the public route cannot reveal a guest's tier. pricing-api validates
/// the token itself (pinned ES256, issuer, audience, lifetime).
/// </summary>
public static class PricingAuth
{
    /// <summary><c>aud</c> of booking-api's token for pricing-api (ADR 0014 section 6); fixed, never the user audience.</summary>
    public const string ServiceAudience = "pricing-api";
    public const string MemberPriceScope = "prices.member";
    public const string BookingApiClient = "booking-api";
    public const string ScopeClaim = "scope";
    public const string ClientIdClaim = "client_id";

    public static IServiceCollection AddPricingAuth(this IServiceCollection services)
    {
        services.AddOptions<JwtValidationOptions>().BindConfiguration(JwtValidationOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<SigningKeyCache>();
        // Internal plain-HTTP URL on the container network (deployment.md 4.2); the document holds public keys only.
        services.AddHttpClient(SigningKeyCache.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(3))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtValidationOptions>, SigningKeyCache>((bearer, options, keys) =>
            {
                var jwt = options.Value;
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = ServiceAudience,
                    ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
                    ValidTypes = ["JWT"],
                    IssuerSigningKeyResolver = (_, _, _, _) => keys.Keys,
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = ClientIdClaim,
                };
                bearer.Events = new JwtBearerEvents
                {
                    // Header only, and only with a guest: anonymous quotes (search, the gateway's route) never cost a
                    // validation or a key fetch.
                    OnMessageReceived = async context =>
                    {
                        var header = context.Request.Headers.Authorization.ToString();
                        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && context.Request.Query.ContainsKey("guestId"))
                        {
                            await keys.EnsureAsync(SigningKeyCache.KeyIdOf(header[7..].Trim()), context.HttpContext.RequestAborted);
                        }
                        else
                        {
                            context.NoResult();
                        }
                    },
                };
            });
        return services;
    }

    /// <summary>
    /// True when <paramref name="user"/> (a validated token, or anonymous) is booking-api asking for a member price:
    /// audience <c>pricing-api</c>, client and subject booking-api, scope <c>prices.member</c>.
    /// </summary>
    public static bool MayPriceFor(ClaimsPrincipal user, Guid guestId)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Identity?.IsAuthenticated == true
            && guestId != Guid.Empty
            && user.FindAll("aud").Select(c => c.Value).ToList() is [ServiceAudience]
            && user.FindAll(ClientIdClaim).Select(c => c.Value).ToList() is [BookingApiClient]
            && user.FindAll("sub").Select(c => c.Value).ToList() is [$"client:{BookingApiClient}"]
            && user.FindAll(ScopeClaim).SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Contains(MemberPriceScope, StringComparer.Ordinal);
    }
}
