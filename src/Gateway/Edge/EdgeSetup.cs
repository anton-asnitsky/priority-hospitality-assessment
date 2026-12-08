using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Yarp.ReverseProxy.Transforms;

namespace Gateway.Edge;

/// <summary>Composition of the edge (ADR 0010): trusted proxies, token pre-check, rate limits, CORS and YARP.</summary>
public static partial class EdgeSetup
{
    public const string AuthTokenPolicy = "auth-token";
    public const string AvailabilitySearchPolicy = "availability-search";
    public const string PricingQuotePolicy = "pricing-quote";
    public const string CorsPolicy = "edge-cors";

    private const string PartitionItem = "rate-limit-partition";

    /// <summary>Per-process key: rejection logs can correlate a client but not be reversed to its address.</summary>
    private static readonly byte[] LogKey = RandomNumberGenerator.GetBytes(32);

    public static IServiceCollection AddEdge(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtValidationOptions>().Bind(configuration.GetSection(JwtValidationOptions.SectionName))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<TrustedProxyOptions>().Bind(configuration.GetSection(TrustedProxyOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(o => o.KnownProxies.All(ip => IPAddress.TryParse(ip, out _)), "ForwardedHeaders:KnownProxies must hold IP addresses only.")
            .ValidateOnStart();
        services.AddOptions<CorsOptions>().Bind(configuration.GetSection(CorsOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(o => o.Origins.All(IsOrigin), "Cors:AllowedOrigins must be http(s) origins without a path; '*' is not allowed.")
            .ValidateOnStart();
        services.AddOptions<RateLimitOptions>().Bind(configuration.GetSection(RateLimitOptions.SectionName))
            .Validate(o => IsValid(o.AuthToken) && IsValid(o.AvailabilitySearch) && IsValid(o.PricingQuote) && IsValid(o.Global),
                "RateLimiting values must be positive and within their ranges (AuthToken, AvailabilitySearch, PricingQuote, Global).")
            .ValidateOnStart();

        AddTrustedProxies(services);
        AddTokenPreCheck(services);
        AddRateLimits(services);
        services.AddCors(cors => cors.AddPolicy(CorsPolicy, _ => { }));
        services.AddOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>()
            .Configure<IOptions<CorsOptions>>((cors, allowed) => cors.AddPolicy(CorsPolicy, policy => policy
                .WithOrigins(allowed.Value.Origins)
                .WithMethods("GET", "POST", "PUT", "DELETE")
                .WithHeaders("Authorization", "Content-Type", EdgeMiddleware.CorrelationHeader)
                .WithExposedHeaders("Location", "Retry-After", EdgeMiddleware.CorrelationHeader)));

        services.AddReverseProxy()
            .LoadFromConfig(configuration.GetSection("ReverseProxy"))
            .AddTransforms(context =>
            {
                // The client address the gateway decided on (after trusted-proxy processing) replaces any inbound
                // value, so booking-api can trust exactly one hop (ADR 0016 section 1).
                context.UseDefaultForwarders = false;
                context.AddXForwardedFor(action: ForwardedTransformActions.Set);
                context.AddXForwardedProto(action: ForwardedTransformActions.Set);
            });
        return services;
    }

    private static void AddTrustedProxies(IServiceCollection services) =>
        services.AddOptions<ForwardedHeadersOptions>().Configure<IOptions<TrustedProxyOptions>>((forwarded, trusted) =>
        {
            // With both lists empty the middleware would trust every peer, so no proxy means no processing.
            forwarded.ForwardedHeaders = trusted.Value.KnownProxies.Length > 0 ? ForwardedHeaders.XForwardedFor : ForwardedHeaders.None;
            forwarded.ForwardLimit = 1;
            forwarded.KnownProxies.Clear();
            forwarded.KnownIPNetworks.Clear();
            foreach (var ip in trusted.Value.KnownProxies)
            {
                forwarded.KnownProxies.Add(IPAddress.Parse(ip));
            }
        });

    private static void AddTokenPreCheck(IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<SigningKeyCache>();
        // Internal plain-HTTP URL on the container network (deployment.md 4.2); the document holds public keys only.
        services.AddHttpClient(SigningKeyCache.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(3));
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
                    IssuerSigningKeyResolver = (_, _, _, _) => keys.Keys,
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = "sub",
                    RoleClaimType = "role",
                };
                bearer.Events = new JwtBearerEvents
                {
                    // Load or refresh the keys before validation, so a token signed with a key booking-api just
                    // generated is accepted on its first request.
                    OnMessageReceived = async context =>
                    {
                        var header = context.Request.Headers.Authorization.ToString();
                        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
                        // F-66 (ADR 0014 section 5, RR-08): the SignalR client sends the token as `access_token`, because a
                        // browser WebSocket cannot set headers. Accepted on /hubs/* only; booking-api checks it again.
                        if (token is null
                            && context.Request.Path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase)
                            && context.Request.Query["access_token"] is [{ Length: > 0 } queryToken])
                        {
                            token = queryToken;
                            context.Token = queryToken;
                        }

                        if (token is not null)
                        {
                            await keys.EnsureAsync(SigningKeyCache.KeyIdOf(token), context.HttpContext.RequestAborted);
                        }
                    },
                    OnChallenge = async context =>
                    {
                        // Authentication only: roles and ownership stay in the services (ADR 0010, F-45).
                        context.HandleResponse();
                        context.Response.Headers.WWWAuthenticate = context.AuthenticateFailure is null
                            ? "Bearer"
                            : "Bearer error=\"invalid_token\"";
                        await Problems.WriteAsync(context.HttpContext, StatusCodes.Status401Unauthorized, "unauthorized", "Unauthorized");
                    },
                };
            });
        services.AddAuthorizationBuilder()
            // Deny by default: only the routes and endpoints marked anonymous skip the token check.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
    }

    private static void AddRateLimits(IServiceCollection services) =>
        services.AddRateLimiter(limiter =>
        {
            limiter.AddPolicy(AuthTokenPolicy, context =>
            {
                var limit = Limits(context).AuthToken;
                var key = Partition(context, byUser: false);
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limit.PermitLimit,
                    Window = TimeSpan.FromSeconds(limit.WindowSeconds),
                    QueueLimit = 0,
                });
            });
            limiter.AddPolicy(AvailabilitySearchPolicy, context => PerClient(context, Limits(context).AvailabilitySearch));
            // F-53: quotes are anonymous public data, limited like search (ADR 0016 `pricing-quote`).
            limiter.AddPolicy(PricingQuotePolicy, context => PerClient(context, Limits(context).PricingQuote));
            // Backstop for every route (ADR 0016 `global`): requests per client IP, and concurrent requests overall.
            limiter.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                PartitionedRateLimiter.Create<HttpContext, string>(context =>
                {
                    var limit = Limits(context).Global;
                    var ip = $"ip:{context.Connection.RemoteIpAddress}";
                    return RateLimitPartition.GetSlidingWindowLimiter(ip, _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = limit.PermitLimit,
                        Window = TimeSpan.FromSeconds(limit.WindowSeconds),
                        SegmentsPerWindow = limit.SegmentsPerWindow,
                        QueueLimit = 0,
                    });
                }),
                PartitionedRateLimiter.Create<HttpContext, string>(context =>
                    // F-66: a hub connection is one request that lasts as long as the WebSocket, so it would hold a
                    // concurrency permit for minutes; booking-api caps hub connections per user instead (ADR 0016).
                    context.Request.Path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase)
                        ? RateLimitPartition.GetNoLimiter("hubs")
                        : RateLimitPartition.GetConcurrencyLimiter("all", _ => new ConcurrencyLimiterOptions
                        {
                            PermitLimit = Limits(context).Global.ConcurrentRequests,
                            QueueLimit = 0,
                        })));
            limiter.OnRejected = async (context, _) =>
            {
                var httpContext = context.HttpContext;
                var policy = httpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName
                    ?? (httpContext.GetEndpoint()?.Metadata.GetMetadata<Yarp.ReverseProxy.Model.RouteModel>()?.Config.RateLimiterPolicy)
                    ?? "global";
                TimeSpan? retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)
                    ? wait
                    : TimeSpan.FromSeconds(policy == AvailabilitySearchPolicy ? Limits(httpContext).AvailabilitySearch.WindowSeconds : Limits(httpContext).Global.WindowSeconds);
                var client = httpContext.Items[PartitionItem] as string ?? $"ip:{httpContext.Connection.RemoteIpAddress}";
                var logger = httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Gateway.RateLimiting");
                LogRejected(logger, policy, httpContext.Request.Method, httpContext.Request.Path, Hash(client));
                await Problems.WriteAsync(httpContext, StatusCodes.Status429TooManyRequests, "rate_limited", "Too many requests", retryAfter);
            };
        });

    /// <summary>Sliding window per signed-in user, else per client address.</summary>
    private static RateLimitPartition<string> PerClient(HttpContext context, SearchLimit limit)
    {
        var key = Partition(context, byUser: true);
        return RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = key.StartsWith("user:", StringComparison.Ordinal) ? limit.UserPermitLimit : limit.AnonymousPermitLimit,
            Window = TimeSpan.FromSeconds(limit.WindowSeconds),
            SegmentsPerWindow = limit.SegmentsPerWindow,
            QueueLimit = 0,
        });
    }

    private static RateLimitOptions Limits(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<RateLimitOptions>>().Value;

    /// <summary>The caller's user id when a valid token was sent (and <paramref name="byUser"/>), else the client IP.</summary>
    private static string Partition(HttpContext context, bool byUser)
    {
        var sub = byUser && context.User.Identity?.IsAuthenticated == true ? context.User.FindFirst("sub")?.Value : null;
        var key = sub is not null ? $"user:{sub}" : $"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
        context.Items[PartitionItem] = key;
        return key;
    }

    internal static string Hash(string partition) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(LogKey, Encoding.UTF8.GetBytes(partition)))[..12];

    private static bool IsOrigin(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.AbsolutePath == "/" && string.IsNullOrEmpty(uri.Query) && !origin.EndsWith('/');

    private static bool IsValid(object options) =>
        Validator.TryValidateObject(options, new ValidationContext(options), null, validateAllProperties: true);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rate limit {Policy} rejected {Method} {Path} for client {ClientHash}")]
    private static partial void LogRejected(ILogger logger, string policy, string method, string path, string clientHash);
}
