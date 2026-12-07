using System.ComponentModel.DataAnnotations;

namespace Gateway.Edge;

/// <summary>Token pre-check (ADR 0010): the public ES256 key comes from booking-api's JWKS; no secret here.</summary>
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

/// <summary>Proxies whose <c>X-Forwarded-For</c> is believed (compose: the frontend nginx). Empty = none.</summary>
public sealed class TrustedProxyOptions
{
    public const string SectionName = "ForwardedHeaders";

    [Required]
    public string[] KnownProxies { get; set; } = [];
}

/// <summary>Development origins only (e.g. Vite on :5173); same-origin traffic needs no CORS (ADR 0016 section 3).</summary>
public sealed class CorsOptions
{
    public const string SectionName = "Cors";

    [Required]
    public string[] AllowedOrigins { get; set; } = [];

    /// <summary>The configured origins without blanks (compose passes an empty variable as one empty entry).</summary>
    public string[] Origins => [.. AllowedOrigins.Where(origin => !string.IsNullOrWhiteSpace(origin))];
}

public sealed class FixedWindowLimit
{
    [Range(1, 100_000)]
    public int PermitLimit { get; set; } = 5;

    [Range(1, 3_600)]
    public int WindowSeconds { get; set; } = 60;
}

public sealed class SearchLimit
{
    [Range(1, 100_000)]
    public int AnonymousPermitLimit { get; set; } = 30;

    [Range(1, 100_000)]
    public int UserPermitLimit { get; set; } = 60;

    [Range(1, 3_600)]
    public int WindowSeconds { get; set; } = 60;

    [Range(1, 60)]
    public int SegmentsPerWindow { get; set; } = 6;
}

public sealed class GlobalLimit
{
    [Range(1, 1_000_000)]
    public int PermitLimit { get; set; } = 300;

    [Range(1, 3_600)]
    public int WindowSeconds { get; set; } = 60;

    [Range(1, 60)]
    public int SegmentsPerWindow { get; set; } = 6;

    [Range(1, 100_000)]
    public int ConcurrentRequests { get; set; } = 100;
}

/// <summary>ADR 0016 policies at the edge, section <c>RateLimiting</c> (same names and defaults as booking-api).</summary>
public sealed class RateLimitOptions
{
    public const string SectionName = "RateLimiting";

    [Required]
    public FixedWindowLimit AuthToken { get; set; } = new();

    [Required]
    public SearchLimit AvailabilitySearch { get; set; } = new();

    /// <summary>ADR 0016 <c>pricing-quote</c> (F-53): 60 per minute per client, anonymous or signed in.</summary>
    [Required]
    public SearchLimit PricingQuote { get; set; } = new() { AnonymousPermitLimit = 60, UserPermitLimit = 60 };

    [Required]
    public GlobalLimit Global { get; set; } = new();
}
