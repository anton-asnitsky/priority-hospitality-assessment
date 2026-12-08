using Booking.Application.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Booking.Api.Auth;

/// <summary>The mock issuer (ADR 0014 option A): checks demo credentials and signs an ES256 JWT.</summary>
public sealed class TokenIssuer
{
    private readonly JwtOptions _jwt;
    private readonly JwtSigningKey _signingKey;
    private readonly Dictionary<string, DemoUser> _users;
    private readonly PasswordHasher<DemoUser> _hasher = new();
    private readonly string _dummyHash;
    private readonly TimeProvider _time;

    public TokenIssuer(IOptions<JwtOptions> jwt, JwtSigningKey signingKey, IOptions<DemoUsersOptions> users, TimeProvider time)
    {
        _jwt = jwt.Value;
        _signingKey = signingKey;
        _time = time;
        _users = users.Value.DemoUsers.ToDictionary(user => user.Username, StringComparer.OrdinalIgnoreCase);
        // Unknown users are verified against this hash too, so response time does not reveal valid usernames.
        _dummyHash = _hasher.HashPassword(new DemoUser(), Guid.NewGuid().ToString());
    }

    /// <summary>
    /// Rate-limit partition for a username: each demo user has its own, every unknown name shares one,
    /// so the number of partitions stays bounded however many names an attacker tries.
    /// </summary>
    public string RateLimitPartition(string username) =>
        _users.TryGetValue(username, out var user) ? user.Username.ToUpperInvariant() : "*unknown*";

    public IssuedToken? Issue(string username, string password)
    {
        var known = _users.TryGetValue(username, out var user);
        var result = _hasher.VerifyHashedPassword(user ?? new DemoUser(), known ? user!.PasswordHash : _dummyHash, password);
        if (!known || result == PasswordVerificationResult.Failed)
        {
            return null;
        }

        var now = _time.GetUtcNow().UtcDateTime;
        var lifetime = TimeSpan.FromMinutes(_jwt.LifetimeMinutes);
        var claims = new Dictionary<string, object>
        {
            [JwtRegisteredClaimNames.Sub] = user!.UserId.ToString(),
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N"),
            [AuthClaims.Role] = user.Role.ToString(),
        };
        if (user.Role == UserRole.Guest)
        {
            claims[AuthClaims.GuestId] = user.GuestId!.Value.ToString();
        }

        if (user.Role == UserRole.Staff)
        {
            // F-72: always an array, so validators see one claim per hotel.
            claims[AuthClaims.HotelIds] = user.HotelIds.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        }

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _jwt.Issuer,
            Audience = _jwt.Audience,
            Claims = claims,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + lifetime,
            SigningCredentials = _signingKey.SigningCredentials,
        });

        return new IssuedToken(token, (int)lifetime.TotalSeconds, user.Role, user.Role == UserRole.Guest ? user.GuestId : null);
    }
}

public sealed record IssuedToken(string AccessToken, int ExpiresIn, UserRole Role, Guid? GuestId);

/// <summary>Custom claim names (ADR 0014 section 2). No personal data in tokens.</summary>
public static class AuthClaims
{
    public const string Role = "role";
    public const string GuestId = "guest_id";

    /// <summary>F-72: the hotels a Staff member works at, a JSON array of id strings (<c>["1"]</c>, ADR 0014).</summary>
    public const string HotelIds = "hotel_ids";

    /// <summary>F-72 security review: a longer <see cref="HotelIds"/> list is refused as malformed.</summary>
    public const int MaxHotelIds = 50;

    /// <summary>
    /// The <see cref="HotelIds"/> values of a principal (one claim per array element). A malformed or non-positive
    /// value, or more than <see cref="MaxHotelIds"/> values, grants nothing: the caller then has no hotel at all, as
    /// analytics-api decides (F-68).
    /// </summary>
    public static IReadOnlyList<int> ParseHotelIds(IEnumerable<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var ids = new List<int>();
        foreach (var value in values)
        {
            if (ids.Count == MaxHotelIds || !int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) || id < 1)
            {
                return [];
            }

            ids.Add(id);
        }

        return [.. ids.Distinct()];
    }
}
