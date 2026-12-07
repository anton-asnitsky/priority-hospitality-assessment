using System.Net.Http.Headers;
using System.Net.Http.Json;
using Booking.Api.Auth;
using Booking.IntegrationTests.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Booking.IntegrationTests.Persistence;

/// <summary>The API on the test container's database, connected as <c>booking_app</c> (ADR 0018 rule 8).</summary>
public class BookingApiFactory(PostgresFixture database) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseSetting("ConnectionStrings:BookingDb", database.AppConnectionString);
        builder.UseSetting("RateLimiting:AuthToken:PermitLimit", "1000");
        // Every test client shares one address; the F-46 limits have their own tests (AvailabilityRateLimitTests).
        builder.UseSetting("RateLimiting:AvailabilitySearch:AnonymousPermitLimit", "100000");
        builder.UseSetting("RateLimiting:AvailabilitySearch:UserPermitLimit", "100000");
    }

    /// <summary>A client with a bearer token of a demo user (passwords: <c>&lt;user&gt;-demo</c>).</summary>
    public async Task<HttpClient> CreateClientAsAsync(string username)
    {
        var client = CreateClient();
        using var response = await client.PostAsJsonAsync("/api/auth/token", new { username, password = $"{username}-demo" });
        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<TokenResponse>(AuthApiFactory.JsonOptions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.AccessToken);
        return client;
    }
}
