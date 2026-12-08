using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Gateway.IntegrationTests;

/// <summary>
/// Stands in for booking-api and the SPA's nginx on a real loopback port: it publishes a JWKS, answers readiness,
/// echoes every <c>/api</c> request (method, path, headers) and serves an HTML page with its own CSP.
/// </summary>
public sealed class FakeUpstream : IAsyncDisposable
{
    public const string Issuer = "priority-hospitality-mock-issuer";
    public const string Audience = "priority-hospitality-api";
    public const string SpaCsp = "default-src 'self'; style-src 'self' 'nonce-from-nginx'";

    private readonly WebApplication _app;
    private volatile ECDsaSecurityKey _key = NewKey();
    private int _jwksFetches;

    private FakeUpstream(WebApplication app) => _app = app;

    public string Address { get; private set; } = string.Empty;

    public int JwksFetches => Volatile.Read(ref _jwksFetches);

    /// <summary>How long the JWKS endpoint takes to answer (a slow booking-api).</summary>
    public TimeSpan JwksDelay { get; set; } = TimeSpan.Zero;

    /// <summary>Requests that reached the upstream, newest last.</summary>
    public ConcurrentQueue<ReceivedRequest> Received { get; } = new();

    public static async Task<FakeUpstream> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        var upstream = new FakeUpstream(app);
        app.MapGet("/.well-known/jwks.json", async () =>
        {
            Interlocked.Increment(ref upstream._jwksFetches);
            await Task.Delay(upstream.JwksDelay);
            return Results.Text(upstream.Jwks(), "application/json");
        });
        app.MapGet("/health/ready", () => Results.Text("Healthy"));
        IResult Record(HttpContext context)
        {
            upstream.Received.Enqueue(new ReceivedRequest(
                context.Request.Method,
                context.Request.Path + context.Request.QueryString,
                context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase)));
            return Results.Json(new { ok = true });
        }

        app.Map("/api/{**rest}", Record);
        // F-66: the SignalR hub's negotiate and connect requests.
        app.Map("/hubs/{**rest}", Record);
        app.MapFallback((HttpContext context) =>
        {
            context.Response.Headers.ContentSecurityPolicy = SpaCsp;
            return Results.Content("<!doctype html><title>spa</title>", "text/html");
        });
        await app.StartAsync();
        upstream.Address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return upstream;
    }

    /// <summary>booking-api restarted with a new ephemeral key.</summary>
    public void RotateKey() => _key = NewKey();

    public string Token(string role = "Guest", string? sub = null, DateTime? expires = null, string audience = Audience, SecurityKey? key = null, string algorithm = SecurityAlgorithms.EcdsaSha256)
    {
        var now = DateTime.UtcNow;
        var expiry = expires ?? now.AddMinutes(10);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            IssuedAt = expiry.AddMinutes(-30),
            NotBefore = expiry.AddMinutes(-30),
            Expires = expiry,
            Claims = new Dictionary<string, object> { ["sub"] = sub ?? Guid.CreateVersion7().ToString(), ["role"] = role },
            SigningCredentials = new SigningCredentials(key ?? _key, algorithm),
        });
    }

    public static ECDsaSecurityKey NewKey()
    {
        var key = new ECDsaSecurityKey(ECDsa.Create(ECCurve.NamedCurves.nistP256));
        key.KeyId = Base64UrlEncoder.Encode(key.ComputeJwkThumbprint());
        return key;
    }

    private string Jwks()
    {
        var jwk = JsonWebKeyConverter.ConvertFromECDsaSecurityKey(_key);
        return $$"""{"keys":[{"kty":"EC","crv":"{{jwk.Crv}}","x":"{{jwk.X}}","y":"{{jwk.Y}}","kid":"{{jwk.Kid}}","use":"sig","alg":"ES256"}]}""";
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();
}

public sealed record ReceivedRequest(string Method, string PathAndQuery, IReadOnlyDictionary<string, string> Headers);
