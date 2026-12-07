using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Notification.Worker.Application;
using Notification.Worker.Infrastructure.Contacts.Generated;

namespace Notification.Worker.Infrastructure.Contacts;

/// <summary>
/// <c>BookingApi:*</c>: where booking-api's internal endpoints are and this worker's service client (ADR 0014 section 6).
/// The secret is this service's own credential; booking-api keeps only its SHA-256 (T-51).
/// </summary>
public sealed class BookingApiOptions
{
    public const string SectionName = "BookingApi";

    /// <summary>Internal network address, e.g. <c>http://booking-api:8080</c>. Its host is the only one a token goes to.</summary>
    public Uri BaseUrl { get; set; } = new("http://booking-api:8080");

    public string ClientId { get; set; } = "notification";

    public string ClientSecret { get; set; } = string.Empty;

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Outside Development the published demo secret (<see cref="DemoClientSecret"/>) is refused at start-up unless this
    /// is set; the local compose demo sets it explicitly, like booking-api (proposed residual RR-19).
    /// </summary>
    public bool AllowDemoClientSecret { get; set; }

    public const string DemoClientSecret = "dev-only-notification-client";
}

/// <summary>
/// Client-credentials token for booking-api (<c>POST /internal/auth/token</c>, scope <c>guests.contact</c>), cached until
/// 30 s before it expires. Kiota asks for it per request and attaches it only for the configured host
/// (<see cref="AllowedHostsValidator"/>, T-51).
/// </summary>
internal sealed class ServiceTokenProvider(HttpClient http, IOptions<BookingApiOptions> options, TimeProvider time) : IAccessTokenProvider, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _token;
    private DateTimeOffset _expiresAt;

    public AllowedHostsValidator AllowedHostsValidator { get; } = new([options.Value.BaseUrl.Host]);

    public async Task<string> GetAuthorizationTokenAsync(Uri uri, Dictionary<string, object>? additionalAuthenticationContext = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        // Host, scheme and port must all match booking-api's configured address (Kiota's validator checks the host only).
        var allowed = options.Value.BaseUrl;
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

            var settings = options.Value;
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = settings.ClientId,
                ["client_secret"] = settings.ClientSecret,
                ["scope"] = "guests.contact",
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

/// <summary>
/// <see cref="IGuestContactClient"/> through the Kiota client generated from <c>docs/api/booking-internal.yaml</c>
/// (D-15, <c>scripts/generate-clients.sh</c>). Kiota's retry and redirect handlers are not attached: a token never
/// follows a redirect, and retries belong to the message (in-process attempts, delay tiers). 404 = the guest no longer
/// exists; every other failure throws and the message is retried.
/// </summary>
internal sealed class BookingContactClient(HttpClient http, ServiceTokenProvider tokens, IOptions<BookingApiOptions> options) : IGuestContactClient
{
    public async Task<GuestContact?> FindAsync(Guid guestId, CancellationToken cancellationToken)
    {
        using var adapter = new HttpClientRequestAdapter(new BaseBearerTokenAuthenticationProvider(tokens), httpClient: http)
        {
            BaseUrl = options.Value.BaseUrl.ToString().TrimEnd('/'),
        };
        var client = new BookingInternalClient(adapter);
        try
        {
            var contact = await client.Internal.Guests[guestId].Contact.GetAsync(cancellationToken: cancellationToken);
            return contact is { Email: { Length: > 0 } email, FirstName: { } firstName }
                ? new GuestContact(email, firstName)
                : throw new InvalidOperationException("booking-api returned an incomplete contact.");
        }
        catch (ApiException ex) when (ex.ResponseStatusCode == 404)
        {
            return null;
        }
        catch (ApiException ex) when (ex.ResponseStatusCode == 401)
        {
            // The next attempt (in-process retry) asks for a new token.
            tokens.Invalidate();
            throw;
        }
    }
}
