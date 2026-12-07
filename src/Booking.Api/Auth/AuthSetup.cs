using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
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

    /// <summary>The partition a request was counted in, kept so a rejection logs the same client.</summary>
    private const string PartitionItem = "rate-limit-partition";

    /// <summary>Random per process: logged client keys cannot be reversed by hashing every IPv4 address.</summary>
    private static readonly byte[] LogKey = RandomNumberGenerator.GetBytes(32);

    public static IServiceCollection AddMockAuthentication(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        // One key per process, shared by every options instance (IOptions and the start-up validator).
        var ephemeralKey = new Lazy<string>(() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .PostConfigure(jwt =>
            {
                if (jwt.GenerateEphemeralKey && string.IsNullOrEmpty(jwt.SigningKey))
                {
                    jwt.SigningKey = ephemeralKey.Value;
                }
            })
            .ValidateDataAnnotations()
            .Validate(jwt => jwt.SigningKeyBytes.Length >= JwtOptions.MinimumKeyBytes,
                $"Jwt:SigningKey must be at least {JwtOptions.MinimumKeyBytes} bytes (HS256).")
            .Validate(jwt => environment.IsDevelopment() || jwt.SigningKey != JwtOptions.DevelopmentSigningKey,
                "Jwt:SigningKey is the documented development key; set Jwt__SigningKey outside Development.")
            .ValidateOnStart();
        services.AddOptions<DemoUsersOptions>()
            .Bind(configuration.GetSection(DemoUsersOptions.SectionName))
            .Validate(options => options.DemoUsers.All(user => user.Role != UserRole.Guest || user.GuestId is not null),
                "Every Guest demo user needs a GuestId.")
            .ValidateOnStart();
        services.AddOptions<AuthTokenRateLimitOptions>()
            .Bind(configuration.GetSection(AuthTokenRateLimitOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<AvailabilitySearchRateLimitOptions>()
            .Bind(configuration.GetSection(AvailabilitySearchRateLimitOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<TokenIssuer>();
        services.AddSingleton<UsernameRateLimiter>();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(jwt.SigningKeyBytes),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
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

    private static async Task WriteProblemAsync(HttpContext httpContext, int status, string code)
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
