using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Booking.Api.Auth;
using Booking.Application.Guests;
using Booking.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.IntegrationTests.Auth;

/// <summary>
/// Hosts the API with a test-only controller (no protected business endpoint exists before F-12..F-16)
/// and a generous token rate limit, so tests do not throttle each other.
/// </summary>
public class AuthApiFactory : WebApplicationFactory<Program>
{
    public const string GuestPassword = "guest1-demo";

    /// <summary>The API's wire format: camelCase, enums as names.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    protected virtual int TokenPermitLimit => 1_000;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseSetting("RateLimiting:AuthToken:PermitLimit", TokenPermitLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        // A known ES256 key, so BearerValidationTests can forge tokens with exactly one parameter wrong.
        builder.UseSetting("Jwt:SigningKey", TestKeys.IssuerPem);
        builder.ConfigureTestServices(services =>
        {
            services.AddControllers().AddApplicationPart(typeof(ProbeController).Assembly);
            // No database here: the F-62 deny-list answers "not erased" (GuestPrivacyEndpointTests cover erased guests).
            services.AddSingleton<IErasedGuests>(new NoErasedGuests());
        });
    }

    public async Task<HttpClient> CreateClientAsAsync(string username, string password)
    {
        var client = CreateClient();
        using var response = await client.PostAsJsonAsync("/api/auth/token", new { username, password });
        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<TokenResponse>(JsonOptions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.AccessToken);
        return client;
    }
}

/// <summary>Same API with the production token limit (5 per window).</summary>
public sealed class StrictRateLimitApiFactory : AuthApiFactory
{
    protected override int TokenPermitLimit => 5;
}

/// <summary>Test-only endpoints that exercise the fallback policy, a role policy and <see cref="ICurrentUser"/>.</summary>
[ApiController]
[Route("test/auth")]
public sealed class ProbeController(ICurrentUser currentUser) : ControllerBase
{
    /// <summary>No attribute: protected by the deny-by-default fallback policy.</summary>
    [HttpGet("me")]
    public IActionResult Me() => Ok(new ProbeResponse(currentUser.UserId, currentUser.Role, currentUser.GuestId));

    [HttpGet("staff")]
    [Authorize(Policy = AuthPolicies.StaffOrAdmin)]
    public IActionResult StaffOnly() => Ok();
}

public sealed record ProbeResponse(Guid? UserId, UserRole? Role, Guid? GuestId);

/// <summary>The F-62 deny-list without a database: nobody is erased.</summary>
internal sealed class NoErasedGuests : IErasedGuests
{
    public Task<bool> IsErasedAsync(Guid guestId, CancellationToken cancellationToken) => Task.FromResult(false);

    public void MarkErased(Guid guestId)
    {
    }
}
