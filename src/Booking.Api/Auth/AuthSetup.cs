using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Booking.Application.Guests;
using Booking.Application.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Booking.Api.Auth;

/// <summary>Authentication, authorisation and the token endpoint's rate limits (ADR 0014, ADR 0016, F-11).</summary>
public static class AuthSetup
{
    public const string TokenRateLimitPolicy = "auth-token";
    public const string AvailabilitySearchRateLimitPolicy = "availability-search";
    public const string GuestExportRateLimitPolicy = "guest-export";
    public const string GuestPreferencesRateLimitPolicy = "guest-preferences";

    /// <summary>F-70: reads and saves of preferences (special-category data) per user per minute.</summary>
    public const int GuestPreferencesPermitLimit = 60;

    /// <summary>The partition a request was counted in, kept so a rejection logs the same client.</summary>
    internal const string PartitionItem = "rate-limit-partition";

    /// <summary>Random per process: logged client keys cannot be reversed by hashing every IPv4 address.</summary>
    private static readonly byte[] LogKey = RandomNumberGenerator.GetBytes(32);

    public static IServiceCollection AddMockAuthentication(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(jwt => (jwt.GenerateEphemeralKey && string.IsNullOrWhiteSpace(jwt.SigningKey)) || IsValidSigningKey(jwt.SigningKey),
                "Jwt:SigningKey must be an EC P-256 private key in PEM (ES256), or empty with Jwt:GenerateEphemeralKey=true.")
            .ValidateOnStart();
        services.AddSingleton<JwtSigningKey>();
        services.AddOptions<DemoUsersOptions>()
            .Bind(configuration.GetSection(DemoUsersOptions.SectionName))
            .Validate(options => options.DemoUsers.All(user => user.Role != UserRole.Guest || user.GuestId is not null),
                "Every Guest demo user needs a GuestId.")
            .Validate(options => options.DemoUsers.All(user => user.Role != UserRole.Staff || (user.HotelIds.Count > 0 && user.HotelIds.All(id => id > 0))),
                "Every Staff demo user needs HotelIds (F-72).")
            .Validate(options => options.DemoUsers.All(user => user.Role == UserRole.Staff || user.HotelIds.Count == 0),
                "Only Staff demo users have HotelIds (F-72).")
            .ValidateOnStart();
        services.AddOptions<AuthTokenRateLimitOptions>()
            .Bind(configuration.GetSection(AuthTokenRateLimitOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<AvailabilitySearchRateLimitOptions>()
            .Bind(configuration.GetSection(AvailabilitySearchRateLimitOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<GuestExportRateLimitOptions>()
            .Bind(configuration.GetSection(GuestExportRateLimitOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<TokenIssuer>();
        services.AddSingleton<UsernameRateLimiter>();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>, JwtSigningKey>((bearer, jwtOptions, signingKey) =>
            {
                var jwt = jwtOptions.Value;
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = signingKey.PublicKey,
                    ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = "sub",
                    RoleClaimType = AuthClaims.Role,
                };
                bearer.Events = new JwtBearerEvents
                {
                    // F-62 (ADR 0015 step 4): the token of an erased guest is refused until it expires.
                    OnTokenValidated = async context =>
                    {
                        if (context.Principal?.FindFirst(AuthClaims.GuestId)?.Value is { } claim
                            && Guid.TryParse(claim, out var guestId)
                            && await context.HttpContext.RequestServices.GetRequiredService<IErasedGuests>()
                                .IsErasedAsync(guestId, context.HttpContext.RequestAborted))
                        {
                            context.Fail("The guest was erased.");
                        }
                    },
                    // F-66 (ADR 0014 section 5, RR-08): a browser WebSocket cannot send headers, so the SignalR client
                    // passes the token as `access_token`. Accepted on the hub path only, never for the REST API.
                    OnMessageReceived = context =>
                    {
                        if (context.HttpContext.Request.Path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase)
                            && string.IsNullOrEmpty(context.HttpContext.Request.Headers.Authorization)
                            && context.Request.Query["access_token"] is [{ Length: > 0 } token])
                        {
                            context.Token = token;
                        }

                        return Task.CompletedTask;
                    },
                    OnChallenge = async context =>
                    {
                        // Keep the WWW-Authenticate header, answer with ProblemDetails instead of an empty body.
                        context.HandleResponse();
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.Response.Headers.WWWAuthenticate = context.AuthenticateFailure is null
                            ? "Bearer"
                            : "Bearer error=\"invalid_token\"";
                        await WriteProblemAsync(context.HttpContext, StatusCodes.Status401Unauthorized, "unauthorized");
                    },
                    OnForbidden = context =>
                        WriteProblemAsync(context.HttpContext, StatusCodes.Status403Forbidden, "forbidden"),
                };
            });

        services.AddAuthorizationBuilder()
            // Deny by default: every endpoint needs a valid token unless it opts out with [AllowAnonymous].
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(AuthPolicies.GuestOrAbove, policy => policy.RequireRole(nameof(UserRole.Guest), nameof(UserRole.Staff), nameof(UserRole.Admin)))
            .AddPolicy(AuthPolicies.StaffOrAdmin, policy => policy.RequireRole(nameof(UserRole.Staff), nameof(UserRole.Admin)))
            .AddPolicy(AuthPolicies.AdminOnly, policy => policy.RequireRole(nameof(UserRole.Admin)));

        services.AddRateLimiter(limiter =>
        {
            limiter.AddPolicy(TokenRateLimitPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<AuthTokenRateLimitOptions>>().Value;
                var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                context.Items[PartitionItem] = $"ip:{ip}";
                return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limits.PermitLimit,
                    Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                    QueueLimit = 0,
                });
            });
            // F-46: anonymous search is partitioned by client IP (the forwarded-headers middleware has already
            // replaced the proxy's address with the browser's, ADR 0016 section 1); a signed-in caller by user id,
            // with a higher limit. Sliding window, so a burst at a window edge cannot double the rate.
            limiter.AddPolicy(AvailabilitySearchRateLimitPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<AvailabilitySearchRateLimitOptions>>().Value;
                var userId = context.RequestServices.GetRequiredService<ICurrentUser>().UserId;
                var (key, permits) = userId is { } id
                    ? ($"user:{id}", limits.UserPermitLimit)
                    : ($"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}", limits.AnonymousPermitLimit);
                context.Items[PartitionItem] = key;
                return RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = permits,
                    Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                    SegmentsPerWindow = limits.SegmentsPerWindow,
                    QueueLimit = 0,
                });
            });
            // F-62: per user; the endpoint needs a token, so there is always a sub.
            limiter.AddPolicy(GuestExportRateLimitPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<GuestExportRateLimitOptions>>().Value;
                var userId = context.RequestServices.GetRequiredService<ICurrentUser>().UserId;
                var key = userId is { } id ? $"user:{id}" : $"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
                context.Items[PartitionItem] = key;
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limits.PermitLimit,
                    Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                    QueueLimit = 0,
                });
            });
            // F-70: per user, so Staff cannot sweep dietary data quickly (security review).
            limiter.AddPolicy(GuestPreferencesRateLimitPolicy, context =>
            {
                var userId = context.RequestServices.GetRequiredService<ICurrentUser>().UserId;
                var key = userId is { } id ? $"user:{id}" : $"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
                context.Items[PartitionItem] = key;
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = GuestPreferencesPermitLimit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                });
            });
            limiter.OnRejected = async (context, _) =>
            {
                var policy = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName ?? "global";
                LogRejection(context.HttpContext, policy);
                // The sliding window reports no Retry-After: a whole window is when every permit is back.
                TimeSpan? retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)
                    ? wait
                    : policy == AvailabilitySearchRateLimitPolicy
                        ? TimeSpan.FromSeconds(context.HttpContext.RequestServices.GetRequiredService<IOptions<AvailabilitySearchRateLimitOptions>>().Value.WindowSeconds)
                        : null;
                var result = TooManyRequests(context.HttpContext, retryAfter);
                await result.ExecuteResultAsync(new ActionContext { HttpContext = context.HttpContext });
            };
        });

        return services;
    }

    private static bool IsValidSigningKey(string pem)
    {
        using var key = JwtSigningKey.Load(pem);
        return key is not null;
    }

    /// <summary>429 ProblemDetails with <c>Retry-After</c> (OpenAPI <c>TooManyRequests</c>).</summary>
    public static ObjectResult TooManyRequests(HttpContext httpContext, TimeSpan? retryAfter)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var seconds = (int)Math.Ceiling((retryAfter ?? TimeSpan.FromSeconds(60)).TotalSeconds);
        httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        return new ObjectResult(new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc6585#section-4",
            Title = "Too many requests",
            Status = StatusCodes.Status429TooManyRequests,
            Extensions =
            {
                ["code"] = "rate_limited",
                ["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier,
            },
        })
        {
            StatusCode = StatusCodes.Status429TooManyRequests,
            ContentTypes = { "application/problem+json" },
        };
    }

    internal static async Task WriteProblemAsync(HttpContext httpContext, int status, string code)
    {
        httpContext.Response.StatusCode = status;
        var problems = httpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = { Status = status, Extensions = { ["code"] = code } },
        });
    }

    /// <summary>
    /// ADR 0016: a rejection is a security event. The client is the partition key (IP or user id) as a keyed hash
    /// (HMAC-SHA256 with a per-process random key, 12 hex digits): enough to correlate a flood within one run,
    /// not reversible to the address.
    /// </summary>
    private static void LogRejection(HttpContext httpContext, string policy)
    {
        var client = httpContext.Items[PartitionItem] as string ?? "unknown";
        var logger = httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Booking.Api.RateLimiting");
        RateLimitLog.Rejected(logger, policy, httpContext.Request.Method, httpContext.Request.Path, ClientHash(client));
    }

    internal static string ClientHash(string partition) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(LogKey, System.Text.Encoding.UTF8.GetBytes(partition)))[..12];
}

/// <summary>Endpoint policies (ADR 0014 section 4); resource ownership is checked by the use cases (<see cref="GuestAccess"/>).</summary>
public static class AuthPolicies
{
    public const string GuestOrAbove = nameof(GuestOrAbove);
    public const string StaffOrAdmin = nameof(StaffOrAdmin);
    public const string AdminOnly = nameof(AdminOnly);
}

internal static partial class RateLimitLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Rate limit {Policy} rejected {Method} {Path} for client {ClientHash}")]
    public static partial void Rejected(ILogger logger, string policy, string method, string path, string clientHash);
}
