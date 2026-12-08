using System.ComponentModel.DataAnnotations;
using Booking.Application.Security;

namespace Booking.Api.Auth;

/// <summary>
/// JWT settings (section <c>Jwt</c>). The ES256 private key comes from the environment (<c>Jwt__SigningKey</c>, PEM)
/// and stays in booking-api; validators such as the gateway read the public key from
/// <c>GET /.well-known/jwks.json</c> and hold no secret (ADR 0014, deployment.md 4.2, F-50).
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required]
    public string Issuer { get; set; } = "priority-hospitality-mock-issuer";

    [Required]
    public string Audience { get; set; } = "priority-hospitality-api";

    /// <summary>EC P-256 private key in PEM (SEC 1 or PKCS#8). Empty only with <see cref="GenerateEphemeralKey"/>.</summary>
    public string SigningKey { get; set; } = string.Empty;

    [Range(1, 120)]
    public int LifetimeMinutes { get; set; } = 30;

    /// <summary>
    /// When <see cref="SigningKey"/> is empty, generate a P-256 key for this process instead of failing (F-40: the
    /// compose demo needs no key, and no key is committed). Tokens then die with the process, which the in-memory
    /// SPA session already does on reload (ADR 0014). Validators follow through the JWKS.
    /// </summary>
    public bool GenerateEphemeralKey { get; set; }
}

/// <summary>Hard-coded demo users (A-05), section <c>Auth:DemoUsers</c>. Passwords are stored as PBKDF2 hashes only.</summary>
public sealed class DemoUsersOptions
{
    public const string SectionName = "Auth";

    public IList<DemoUser> DemoUsers { get; } = [];
}

public sealed class DemoUser
{
    [Required]
    public string Username { get; set; } = string.Empty;

    /// <summary>ASP.NET Core Identity <c>PasswordHasher</c> v3 hash (PBKDF2-HMAC-SHA512).</summary>
    [Required]
    public string PasswordHash { get; set; } = string.Empty;

    public Guid UserId { get; set; }

    public UserRole Role { get; set; }

    /// <summary>Required for Guest users; matches a seeded guest (F-10).</summary>
    public Guid? GuestId { get; set; }

    /// <summary>F-72: required for Staff users, the hotels they work at (the <c>hotel_ids</c> claim).</summary>
    public IList<int> HotelIds { get; } = [];
}

/// <summary>Brute-force guard of <c>POST /api/auth/token</c> (ADR 0016 policy <c>auth-token</c>), section <c>RateLimiting:AuthToken</c>.</summary>
public sealed class AuthTokenRateLimitOptions
{
    public const string SectionName = "RateLimiting:AuthToken";

    [Range(1, 10_000)]
    public int PermitLimit { get; set; } = 5;

    [Range(1, 3_600)]
    public int WindowSeconds { get; set; } = 60;
}

/// <summary>
/// ADR 0016 policy <c>availability-search</c> (F-46, B-18), section <c>RateLimiting:AvailabilitySearch</c>: a sliding
/// window per client IP for anonymous callers and per user (<c>sub</c>) for signed-in ones.
/// </summary>
public sealed class AvailabilitySearchRateLimitOptions
{
    public const string SectionName = "RateLimiting:AvailabilitySearch";

    [Range(1, 100_000)]
    public int AnonymousPermitLimit { get; set; } = 30;

    [Range(1, 100_000)]
    public int UserPermitLimit { get; set; } = 60;

    [Range(1, 3_600)]
    public int WindowSeconds { get; set; } = 60;

    [Range(1, 60)]
    public int SegmentsPerWindow { get; set; } = 6;
}

/// <summary>
/// F-62 policy <c>guest-export</c> (ADR 0015: 3 per hour), section <c>RateLimiting:GuestExport</c>: a fixed window per
/// user (<c>sub</c>). An export is the whole of a guest's data, so it is cheap to ask for and costly to leak.
/// </summary>
public sealed class GuestExportRateLimitOptions
{
    public const string SectionName = "RateLimiting:GuestExport";

    [Range(1, 1_000)]
    public int PermitLimit { get; set; } = 3;

    [Range(1, 86_400)]
    public int WindowSeconds { get; set; } = 3_600;
}
