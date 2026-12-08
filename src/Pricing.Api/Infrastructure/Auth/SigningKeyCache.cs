using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Pricing.Api.Infrastructure.Auth;

/// <summary>
/// booking-api's public signing keys, read from its JWKS (ADR 0014: validators hold no secret). The same rules as the
/// gateway's cache (F-50): refetched hourly, and when a token names an unknown <c>kid</c> (booking-api restarted with a
/// new ephemeral key) at most once per <see cref="JwtValidationOptions.KeyRefreshSeconds"/>, so forged key ids cannot
/// turn into a flood of fetches. A failed fetch keeps the keys it had. Only EC P-256 signing keys are trusted.
/// </summary>
internal sealed partial class SigningKeyCache(
    IHttpClientFactory httpClients,
    IOptions<JwtValidationOptions> options,
    TimeProvider time,
    ILogger<SigningKeyCache> logger) : IDisposable
{
    public const string HttpClientName = "jwks";
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile IReadOnlyList<SecurityKey> _keys = [];
    private DateTimeOffset _lastAttempt = DateTimeOffset.MinValue;
    private DateTimeOffset _lastSuccess = DateTimeOffset.MinValue;

    public IReadOnlyList<SecurityKey> Keys => _keys;

    /// <summary>Makes sure the keys are fresh enough to validate a token that names <paramref name="kid"/>.</summary>
    public async Task EnsureAsync(string? kid, CancellationToken cancellationToken)
    {
        // An unknown kid waits for a fetch already in flight instead of failing with the old keys (F-63 finding P-4,
        // same fix as the gateway's SigningKeyCache).
        if (!NeedsFetch(kid) && !IsUnknown(kid))
        {
            return;
        }

        // pricing-api (F-71 security review): a request never queues behind a running fetch; it validates against the
        // keys it has (booking-api's JWKS down must not stall member quotes for the fetch timeout each).
        if (!await _gate.WaitAsync(0, cancellationToken))
        {
            return;
        }

        try
        {
            if (NeedsFetch(kid))
            {
                await FetchAsync(cancellationToken);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The key id in a bearer token's header, or null when the value is not a JWT.</summary>
    public static string? KeyIdOf(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        try
        {
            return new JsonWebToken(token).Kid;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private bool NeedsFetch(string? kid)
    {
        var now = time.GetUtcNow();
        if (now - _lastSuccess >= MaxAge && now - _lastAttempt >= TimeSpan.FromSeconds(1))
        {
            return true;
        }

        return IsUnknown(kid) && now - _lastAttempt >= TimeSpan.FromSeconds(options.Value.KeyRefreshSeconds);
    }

    private bool IsUnknown(string? kid) => kid is not null && !_keys.Any(key => key.KeyId == kid);

    private async Task FetchAsync(CancellationToken cancellationToken)
    {
        _lastAttempt = time.GetUtcNow();
        try
        {
            using var client = httpClients.CreateClient(HttpClientName);
            var json = await client.GetStringAsync(new Uri(options.Value.JwksUrl ?? throw new InvalidOperationException("Jwt:JwksUrl is not set.")), cancellationToken);
            var set = new JsonWebKeySet(json);
            // Only the issuer's key type is trusted (security review F-50, L2): an RSA or other-curve key slipped into the
            // document is ignored even though ES256 pinning would refuse it later.
            foreach (var rejected in set.Keys.Where(key => !IsIssuerKey(key)).ToList())
            {
                set.Keys.Remove(rejected);
            }

            var keys = set.GetSigningKeys();
            if (keys.Count > 0)
            {
                _keys = [.. keys];
                _lastSuccess = _lastAttempt;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ArgumentException or System.Text.Json.JsonException)
        {
            LogFetchFailed(logger, ex.GetType().Name);
        }
    }

    public void Dispose() => _gate.Dispose();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the signing keys from the JWKS ({Error}); keeping the current keys")]
    private static partial void LogFetchFailed(ILogger logger, string error);

    internal static bool IsIssuerKey(JsonWebKey key) =>
        key.Kty == JsonWebAlgorithmsKeyTypes.EllipticCurve
        && key.Crv == JsonWebKeyECTypes.P256
        && key.Use is null or "sig"
        && key.Alg is null or SecurityAlgorithms.EcdsaSha256;
}
