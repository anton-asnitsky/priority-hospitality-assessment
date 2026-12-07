using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Kiota.Abstractions.Authentication;

namespace BuildingBlocks.ServiceClients;

/// <summary>
/// Where booking-api's internal endpoints are and this service's client (ADR 0014 section 6). The secret is the calling
/// service's own credential; booking-api keeps only its SHA-256 (T-51). Bound from a section per service
/// (<c>BookingApi:*</c>).
/// </summary>
public class ServiceClientOptions
{
    /// <summary>Internal network address, e.g. <c>http://booking-api:8080</c>. Its host is the only one a token goes to.</summary>
    public Uri BaseUrl { get; set; } = new("http://booking-api:8080");

    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Outside Development the service's published demo secret is refused at start-up unless this is set; the local
    /// compose demo sets it explicitly, like booking-api (residual RR-19).
    /// </summary>
    public bool AllowDemoClientSecret { get; set; }
}

/// <summary>
/// Client-credentials token for booking-api (<c>POST /internal/auth/token</c>) with one <paramref name="scope"/>, cached
/// until 30 s before it expires. Kiota asks for it per request and gets it only for booking-api's configured host,
/// scheme and port (<see cref="AllowedHostsValidator"/>, T-51).
/// </summary>
public sealed class ServiceTokenProvider(HttpClient http, ServiceClientOptions settings, string scope, TimeProvider time) : IAccessTokenProvider, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _token;
    private DateTimeOffset _expiresAt;

    public AllowedHostsValidator AllowedHostsValidator { get; } = new([settings.BaseUrl.Host]);

    public async Task<string> GetAuthorizationTokenAsync(Uri uri, Dictionary<string, object>? additionalAuthenticationContext = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        // Host, scheme and port must all match booking-api's configured address (Kiota's validator checks the host only).
        var allowed = settings.BaseUrl;
        if (!AllowedHostsValidator.IsUrlHostValid(uri) || uri.Scheme != allowed.Scheme || uri.Port != allowed.Port)
        {
            return string.Empty;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_token is not null && time.GetUtcNow() < _expiresAt)
            {
                return _token;
            }

            using var form = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = settings.ClientId,
                ["client_secret"] = settings.ClientSecret,
                ["scope"] = scope,
            });
            using var response = await http.PostAsync(new Uri(settings.BaseUrl, "/internal/auth/token"), form, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                // Never the response body: it is an RFC 6749 error code at most, but keep logs free of credentials anyway.
                throw new HttpRequestException($"booking-api refused the service token request ({(int)response.StatusCode}).", null, response.StatusCode);
            }

            var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken)
                ?? throw new HttpRequestException("booking-api returned an empty token response.");
            _token = token.AccessToken;
            _expiresAt = time.GetUtcNow().AddSeconds(Math.Max(0, token.ExpiresIn - 30));
            return _token;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Forgets the cached token, e.g. after booking-api answered 401 (rotated secret or key).</summary>
    public void Invalidate()
    {
        _gate.Wait();
        try
        {
            _token = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
