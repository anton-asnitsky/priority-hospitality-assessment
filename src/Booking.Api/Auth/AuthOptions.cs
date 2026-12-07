using System.ComponentModel.DataAnnotations;
using System.Text;
using Booking.Application.Security;

namespace Booking.Api.Auth;

/// <summary>JWT settings (section <c>Jwt</c>; secret <c>Jwt__SigningKey</c> from the environment, deployment.md 4.2).</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>The documented development key (compose default). Refused outside Development (ADR 0014, RR-02).</summary>
    public const string DevelopmentSigningKey = "dev-only-not-a-secret-change-me-32bytes!";

    /// <summary>HS256 needs at least 256 bits of key material.</summary>
    public const int MinimumKeyBytes = 32;

    [Required]
    public string Issuer { get; set; } = "priority-hospitality-mock-issuer";

    [Required]
    public string Audience { get; set; } = "priority-hospitality-api";

    [Required]
    public string SigningKey { get; set; } = string.Empty;

    [Range(1, 120)]
    public int LifetimeMinutes { get; set; } = 30;

    /// <summary>
    /// When <see cref="SigningKey"/> is empty, generate a random 384-bit key for this process instead of failing
    /// (F-40: the compose demo needs no key, and no key is committed). Tokens then die with the process, which
    /// the in-memory SPA session already does on reload (ADR 0014). Never set where several instances validate.
    /// </summary>
    public bool GenerateEphemeralKey { get; set; }

    public byte[] SigningKeyBytes => Encoding.UTF8.GetBytes(SigningKey);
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
