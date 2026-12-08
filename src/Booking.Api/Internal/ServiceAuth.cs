using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Booking.Api.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Booking.Api.Internal;

/// <summary>
/// <c>ServiceAuth:*</c> (ADR 0014 section 6): the service clients that may call <c>/internal/*</c>. Only a SHA-256 hash of
/// each client secret is configured here; the secret itself lives only in the calling service (T-51).
/// </summary>
public sealed class ServiceAuthOptions
{
    public const string SectionName = "ServiceAuth";

    /// <summary><c>aud</c> of service tokens; user tokens (<c>priority-hospitality-api</c>) are refused on <c>/internal/*</c>.</summary>
    public string Audience { get; set; } = "booking-internal";

    public int TokenLifetimeMinutes { get; set; } = 5;

    /// <summary>Token requests per minute per caller address (the token endpoint is anonymous).</summary>
    public int TokenPermitLimit { get; set; } = 30;

    /// <summary>Internal calls per minute per client (ADR 0016 <c>internal</c>: token bucket, burst = the limit).</summary>
    public int ClientPermitLimit { get; set; } = 600;

    /// <summary>
    /// Outside Development the hashes of the published demo secrets (<see cref="ServiceAuthSetup.DemoSecretHashes"/>) are
    /// refused at start-up unless this is set; the local compose demo sets it explicitly (accepted residual RR-19, both
    /// the <c>notification</c> and the F-53 <c>pricing</c> client).
    /// </summary>
    public bool AllowDemoClientSecret { get; set; }

    /// <summary>Client id -> client. A client without <see cref="ServiceClient.SecretSha256"/> cannot get a token.</summary>
    public Dictionary<string, ServiceClient> Clients { get; } = new(StringComparer.Ordinal);
}

public sealed class ServiceClient
{
    /// <summary>Lower-case hex SHA-256 of the client secret (64 characters).</summary>
    public string SecretSha256 { get; set; } = string.Empty;

    /// <summary>Scopes this client may request, e.g. <c>guests.contact</c>.</summary>
    public IList<string> Scopes { get; } = [];
}

/// <summary>Scopes of service tokens (ADR 0014 section 6).</summary>
public static class ServiceScopes
{
    public const string GuestsContact = "guests.contact";
    public const string EventsRead = "events.read";
    public const string RoomsRead = "rooms.read";
}

/// <summary>Claims of service tokens. <c>sub</c> is <c>client:{id}</c>, never a user id.</summary>
public static class ServiceClaims
{
    public const string ClientId = "client_id";
    public const string Scope = "scope";
}

/// <summary>Client-credentials grant of the mock issuer: same ES256 key and issuer, audience <c>booking-internal</c>.</summary>
public sealed class ServiceTokenIssuer(IOptions<JwtOptions> jwt, IOptions<ServiceAuthOptions> options, JwtSigningKey signingKey, TimeProvider time)
{
    public ServiceToken? Issue(string clientId, string clientSecret, IReadOnlyCollection<string> requestedScopes, out string? error)
    {
        ArgumentNullException.ThrowIfNull(requestedScopes);
        var settings = options.Value;
        // Compare a hash even for unknown clients, so timing does not reveal valid client ids.
        var known = settings.Clients.TryGetValue(clientId, out var client) && client.SecretSha256.Length == 64;
        var expected = known ? client!.SecretSha256 : new string('0', 64);
        var actual = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(clientSecret)));
        var matches = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(actual), Encoding.ASCII.GetBytes(expected.ToLowerInvariant()));
        if (!known || !matches)
        {
            error = "invalid_client";
            return null;
        }

        var granted = requestedScopes.Count == 0 ? client!.Scopes.ToList() : requestedScopes.ToList();
        if (granted.Count == 0 || granted.Any(scope => !client!.Scopes.Contains(scope, StringComparer.Ordinal)))
        {
            error = "invalid_scope";
            return null;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var lifetime = TimeSpan.FromMinutes(settings.TokenLifetimeMinutes);
        var scope = string.Join(' ', granted);
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Value.Issuer,
            Audience = settings.Audience,
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = $"client:{clientId}",
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N"),
                [ServiceClaims.ClientId] = clientId,
                [ServiceClaims.Scope] = scope,
            },
            IssuedAt = now,
            NotBefore = now,
            Expires = now + lifetime,
            SigningCredentials = signingKey.SigningCredentials,
        });
        error = null;
        return new ServiceToken(token, (int)lifetime.TotalSeconds, scope);
    }
}

public sealed record ServiceToken(string AccessToken, int ExpiresIn, string Scope);

/// <summary>Registration of the service-token scheme, its policies and rate limits.</summary>
public static class ServiceAuthSetup
{
    public const string Scheme = "ServiceToken";
    public const string GuestsContactPolicy = "Internal.GuestsContact";
    public const string RoomsReadPolicy = "Internal.RoomsRead";
    public const string TokenRateLimitPolicy = "internal-token";
    public const string ClientRateLimitPolicy = "internal-client";

    /// <summary>SHA-256 of <c>dev-only-notification-client</c>, the published demo secret (compose default, .env.example).</summary>
    public const string DemoSecretSha256 = "b7c04a97cd820547bd6c771c97c969dcec9eef53498817f9c1dc52666cb00629";

    /// <summary>SHA-256 of <c>dev-only-pricing-client</c>, pricing-api's published demo secret (F-53; accepted residual RR-19).</summary>
    public const string PricingDemoSecretSha256 = "3a01c6c84f3d92a127baacd693168df063cb4174dc175486ceb13bbbc24f8586";

    /// <summary>SHA-256 of <c>dev-only-analytics-client</c>, analytics-api's published demo secret (F-68; RR-19).</summary>
    public const string AnalyticsDemoSecretSha256 = "461b1a7cdfc6b2959ef394966513bca555446a23549530ee06a35603a883465c";

    /// <summary>Every published demo secret hash (RR-19).</summary>
    public static readonly IReadOnlyList<string> DemoSecretHashes = [DemoSecretSha256, PricingDemoSecretSha256, AnalyticsDemoSecretSha256];

    private static readonly string[] KnownScopes = [ServiceScopes.GuestsContact, ServiceScopes.EventsRead, ServiceScopes.RoomsRead];

    public static IServiceCollection AddServiceAuthentication(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        services.AddOptions<ServiceAuthOptions>()
            .Bind(configuration.GetSection(ServiceAuthOptions.SectionName))
            .Validate(o => o.Clients.Values.All(c => c.SecretSha256.Length is 0 or 64 && c.SecretSha256.All(char.IsAsciiHexDigit)),
                "ServiceAuth:Clients:*:SecretSha256 must be 64 hex characters (SHA-256 of the client secret).")
            .Validate(o => o.Clients.Values.All(c => c.Scopes.All(scope => KnownScopes.Contains(scope, StringComparer.Ordinal))),
                "ServiceAuth:Clients:*:Scopes may only list known scopes (guests.contact, events.read, rooms.read).")
            // Read from configuration, not IOptions<JwtOptions>, so a bad Jwt section reports its own error first.
            .Validate(o => !string.IsNullOrWhiteSpace(o.Audience) && !string.Equals(o.Audience, configuration["Jwt:Audience"], StringComparison.Ordinal),
                "ServiceAuth:Audience must be set and differ from Jwt:Audience, or service tokens would open the public API.")
            // F-71: pricing-api's audience belongs to booking-api's own token for member prices only.
            .Validate(o => o.Audience != PricingServiceToken.Audience && configuration["Jwt:Audience"] != PricingServiceToken.Audience,
                "Neither ServiceAuth:Audience nor Jwt:Audience may be pricing-api: that audience is reserved for booking-api's member-price token.")
            .Validate(o => o.TokenLifetimeMinutes is >= 1 and <= 60 && o.TokenPermitLimit >= 1 && o.ClientPermitLimit >= 1,
                "ServiceAuth:TokenLifetimeMinutes must be 1..60 and the permit limits at least 1.")
            .Validate(o => environment.IsDevelopment() || o.AllowDemoClientSecret
                    || o.Clients.Values.All(c => !DemoSecretHashes.Contains(c.SecretSha256, StringComparer.OrdinalIgnoreCase)),
                "A ServiceAuth client uses the published demo secret outside Development; set a new secret and hash, or ServiceAuth:AllowDemoClientSecret=true for a local demo.")
            .ValidateOnStart();
        services.AddSingleton<ServiceTokenIssuer>();

        services.AddAuthentication().AddJwtBearer(Scheme);
        services.AddOptions<JwtBearerOptions>(Scheme)
            .Configure<IOptions<JwtOptions>, IOptions<ServiceAuthOptions>, JwtSigningKey>((bearer, jwt, service, signingKey) =>
            {
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Value.Issuer,
                    ValidAudience = service.Value.Audience,
                    IssuerSigningKey = signingKey.PublicKey,
                    ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = ServiceClaims.ClientId,
                };
                // Same 401 / 403 ProblemDetails as the user scheme (AuthSetup).
                bearer.Events = new JwtBearerEvents
                {
                    OnChallenge = async context =>
                    {
                        context.HandleResponse();
                        context.Response.Headers.WWWAuthenticate = context.AuthenticateFailure is null
                            ? "Bearer"
                            : "Bearer error=\"invalid_token\"";
                        await AuthSetup.WriteProblemAsync(context.HttpContext, StatusCodes.Status401Unauthorized, "unauthorized");
                    },
                    OnForbidden = context =>
                        AuthSetup.WriteProblemAsync(context.HttpContext, StatusCodes.Status403Forbidden, "forbidden"),
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(GuestsContactPolicy, policy => policy
                .AddAuthenticationSchemes(Scheme)
                .RequireAuthenticatedUser()
                .RequireClaim(ServiceClaims.ClientId)
                .RequireAssertion(context => HasScope(context.User, ServiceScopes.GuestsContact)))
            .AddPolicy(RoomsReadPolicy, policy => policy
                .AddAuthenticationSchemes(Scheme)
                .RequireAuthenticatedUser()
                .RequireClaim(ServiceClaims.ClientId)
                .RequireAssertion(context => HasScope(context.User, ServiceScopes.RoomsRead)));

        services.AddRateLimiter(limiter =>
        {
            limiter.AddPolicy(TokenRateLimitPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<ServiceAuthOptions>>().Value;
                var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                context.Items[AuthSetup.PartitionItem] = $"ip:{ip}";
                return RateLimitPartition.GetFixedWindowLimiter($"internal-token:{ip}", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limits.TokenPermitLimit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                });
            });
            // ADR 0016 `internal`: a token bucket per service client, refilled evenly over the minute. Runs after
            // authorisation (Program: UseAuthorization first), so the service principal is on the context.
            limiter.AddPolicy(ClientRateLimitPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<ServiceAuthOptions>>().Value;
                var client = context.User.FindFirst(ServiceClaims.ClientId)?.Value ?? "anonymous";
                context.Items[AuthSetup.PartitionItem] = $"client:{client}";
                var permits = limits.ClientPermitLimit;
                return RateLimitPartition.GetTokenBucketLimiter($"internal-client:{client}", _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = permits,
                    TokensPerPeriod = 1,
                    ReplenishmentPeriod = TimeSpan.FromMinutes(1) / permits,
                    QueueLimit = 0,
                });
            });
        });
        return services;
    }

    public static bool HasScope(ClaimsPrincipal user, string scope)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.FindAll(ServiceClaims.Scope)
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Contains(scope, StringComparer.Ordinal);
    }
}
