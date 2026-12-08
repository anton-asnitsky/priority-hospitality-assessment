using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Loyalty.Api.Application;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Loyalty.Api.Infrastructure.Auth;

/// <summary><c>Jwt:*</c>: user tokens of booking-api's mock issuer, validated with the public key from its JWKS.</summary>
public sealed class JwtValidationOptions
{
    public const string SectionName = "Jwt";

    [Required]
    public string Issuer { get; set; } = string.Empty;

    [Required]
    public string Audience { get; set; } = string.Empty;

    /// <summary>Internal URL of booking-api's <c>/.well-known/jwks.json</c> (never routed publicly).</summary>
    [Required]
    [Url]
    public string JwksUrl { get; set; } = string.Empty;

    /// <summary>Shortest time between two key fetches, also when a token names an unknown key id.</summary>
    [Range(1, 3_600)]
    public int KeyRefreshSeconds { get; set; } = 30;
}

/// <summary>
/// ADR 0014 section 4 "service middleware": loyalty-api re-validates every user token itself (pinned ES256, issuer,
/// audience <c>priority-hospitality-api</c>, lifetime) and never trusts identity headers from the gateway. The fallback
/// policy requires a signed-in user; who may read or adjust which member is decided per request by
/// <see cref="LoyaltyAccess"/>.
/// </summary>
public static class LoyaltyAuth
{
    public const string RoleClaim = "role";
    public const string GuestIdClaim = "guest_id";

    public static IServiceCollection AddLoyaltyAuth(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtValidationOptions>().Bind(configuration.GetSection(JwtValidationOptions.SectionName))
            .ValidateDataAnnotations().ValidateOnStart();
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
                    ValidAudience = jwt.Audience,
                    ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
                    // booking-api's access tokens carry typ JWT; any other token type it may issue later is refused.
                    ValidTypes = ["JWT"],
                    IssuerSigningKeyResolver = (_, _, _, _) => keys.Keys,
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = "sub",
                    RoleClaimType = RoleClaim,
                };
                bearer.Events = new JwtBearerEvents
                {
                    // Header only: no token in the query string here (that is for /hubs/* on booking-api).
                    OnMessageReceived = async context =>
                    {
                        var header = context.Request.Headers.Authorization.ToString();
                        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                        {
                            await keys.EnsureAsync(SigningKeyCache.KeyIdOf(header[7..].Trim()), context.HttpContext.RequestAborted);
                        }
                    },
                };
            });
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        return services;
    }

    /// <summary>
    /// The caller from the validated token's claims: exactly one role, and for a Guest the <c>guest_id</c> claim. A
    /// malformed or missing guest id grants nothing: the Guest then matches no member.
    /// </summary>
    public static LoyaltyCaller CallerOf(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var role = user.FindAll(RoleClaim).Select(c => c.Value).ToList() is [var single] ? single : string.Empty;
        Guid? guestId = role == LoyaltyCaller.Guest
            && user.FindAll(GuestIdClaim).Select(c => c.Value).ToList() is [var value]
            && Guid.TryParseExact(value, "D", out var parsed) && parsed != Guid.Empty
                ? parsed
                : null;
        return new LoyaltyCaller(role, guestId);
    }
}
