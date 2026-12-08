using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using Analytics.Api.Application;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Analytics.Api.Infrastructure.Auth;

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
/// ADR 0014 section 4 "service middleware": analytics-api re-validates every user token itself (pinned ES256, issuer,
/// audience <c>priority-hospitality-api</c>, lifetime) and never trusts identity headers from the gateway. The fallback
/// policy requires a signed-in user; the reports need Staff or Admin (<see cref="StaffOrAdmin"/>).
/// </summary>
public static class AnalyticsAuth
{
    public const string StaffOrAdmin = "StaffOrAdmin";
    public const string RoleClaim = "role";
    public const string HotelIdsClaim = "hotel_ids";

    public static IServiceCollection AddAnalyticsAuth(this IServiceCollection services, IConfiguration configuration)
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
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(StaffOrAdmin, policy => policy.RequireAuthenticatedUser().RequireRole(AnalyticsCaller.Staff, AnalyticsCaller.Admin));
        return services;
    }

    /// <summary>The caller from the validated token's claims: one role, and the <c>hotel_ids</c> a Staff token may carry.</summary>
    public static AnalyticsCaller CallerOf(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var role = user.FindAll(RoleClaim).Select(c => c.Value).ToList() is [var single] ? single : string.Empty;
        var hotels = user.FindAll(HotelIdsClaim)
            .Select(c => int.TryParse(c.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : (int?)null)
            .ToList();
        // A malformed hotel claim grants nothing: the caller then has no hotel at all, not the default one.
        IReadOnlyList<int> hotelIds = hotels.Any(h => h is null) ? [-1] : [.. hotels.Select(h => h!.Value)];
        return new AnalyticsCaller(role, hotelIds);
    }
}
