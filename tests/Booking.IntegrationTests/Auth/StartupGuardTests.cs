using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Booking.Api.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;

namespace Booking.IntegrationTests.Auth;

/// <summary>ADR 0014 section 1: the API refuses to start with a weak or the documented dev signing key outside Development.</summary>
public class StartupGuardTests
{
    public static TheoryData<string, string> InvalidSigningKeys => new()
    {
        { "Production", "" },
        { "Production", "dev-only-not-a-secret-change-me-32bytes!" },
        { "Production", TestKeys.NewPem(ECCurve.NamedCurves.nistP384) },
        { "Production", TestKeys.NewRsaPem() },
        { "Development", "too-short" },
    };

    [Theory]
    [MemberData(nameof(InvalidSigningKeys))]
    public void Anything_but_a_p256_private_key_stops_startup(string environment, string signingKey)
    {
        // ES256 only (ADR 0014, F-50): an HS256 secret, another curve or an RSA key is refused; an empty key only
        // with GenerateEphemeralKey (Development sets it, Production does not).
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment(environment)
            .UseSetting("Jwt:SigningKey", signingKey));

        Should.Throw<OptionsValidationException>(() => factory.CreateClient()).Message.ShouldContain("SigningKey");
    }

    [Theory]
    [InlineData("ForwardedHeaders:KnownProxies:0", "frontend", "KnownProxies")]
    [InlineData("ForwardedHeaders:KnownProxies:0", "10.0.0.0/8", "KnownProxies")]
    [InlineData("RateLimiting:AvailabilitySearch:AnonymousPermitLimit", "0", "AnonymousPermitLimit")]
    [InlineData("RateLimiting:AvailabilitySearch:SegmentsPerWindow", "0", "SegmentsPerWindow")]
    public void Invalid_edge_settings_stop_startup(string key, string value, string named)
    {
        // F-46: a proxy must be an IP address (no host names or ranges) and rate limits must be positive.
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseSetting(key, value));

        Should.Throw<OptionsValidationException>(() => factory.CreateClient()).Message.ShouldContain(named);
    }

    public static TheoryData<string, string, string> InvalidServiceAuthSettings => new()
    {
        { "ServiceAuth:Audience", "priority-hospitality-api", "Audience" },
        { "ServiceAuth:Audience", "", "Audience" },
        { "ServiceAuth:TokenLifetimeMinutes", "0", "TokenLifetimeMinutes" },
        { "ServiceAuth:ClientPermitLimit", "0", "permit limits" },
        { "ServiceAuth:Clients:notification:SecretSha256", "not-a-hash", "SecretSha256" },
        { "ServiceAuth:Clients:notification:Scopes:0", "admin", "Scopes" },
    };

    [Theory]
    [MemberData(nameof(InvalidServiceAuthSettings))]
    public void Invalid_service_auth_settings_stop_startup(string key, string value, string named)
    {
        // F-52 (ADR 0014 section 6): a service audience equal to the user audience would open the public API.
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseSetting(key, value));

        Should.Throw<OptionsValidationException>(() => factory.CreateClient()).Message.ShouldContain(named);
    }

    [Theory]
    [InlineData("notification", Booking.Api.Internal.ServiceAuthSetup.DemoSecretSha256, false, true)]
    [InlineData("notification", Booking.Api.Internal.ServiceAuthSetup.DemoSecretSha256, true, false)]
    [InlineData("pricing", Booking.Api.Internal.ServiceAuthSetup.PricingDemoSecretSha256, false, true)]
    [InlineData("pricing", Booking.Api.Internal.ServiceAuthSetup.PricingDemoSecretSha256, true, false)]
    [InlineData("analytics", Booking.Api.Internal.ServiceAuthSetup.AnalyticsDemoSecretSha256, false, true)]
    [InlineData("analytics", Booking.Api.Internal.ServiceAuthSetup.AnalyticsDemoSecretSha256, true, false)]
    public void Published_demo_client_secret_needs_an_explicit_opt_in_outside_development(string clientId, string hash, bool allow, bool refused)
    {
        // RR-19 (accepted): every published demo hash (notification, pricing, analytics) is in the repo.
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .UseSetting("Jwt:SigningKey", TestKeys.NewPem(ECCurve.NamedCurves.nistP256))
            .UseSetting($"ServiceAuth:Clients:{clientId}:SecretSha256", hash)
            .UseSetting("ServiceAuth:AllowDemoClientSecret", allow ? "true" : "false"));

        if (refused)
        {
            Should.Throw<OptionsValidationException>(() => factory.CreateClient()).Message.ShouldContain("demo secret");
        }
        else
        {
            using var client = factory.CreateClient();
            client.ShouldNotBeNull();
        }
    }

    [Fact]
    public void P256_key_starts_in_production()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .UseSetting("Jwt:SigningKey", TestKeys.NewPem(ECCurve.NamedCurves.nistP256)));

        using var client = factory.CreateClient();
        client.ShouldNotBeNull();
    }

    [Fact]
    public async Task Ephemeral_key_starts_in_production_and_its_tokens_validate()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new EphemeralKeyFactory();
        using var client = factory.CreateClient();

        using var tokenResponse = await client.PostAsJsonAsync("/api/auth/token", new { username = "guest1", password = AuthApiFactory.GuestPassword }, ct);
        tokenResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var token = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>(AuthApiFactory.JsonOptions, ct);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.AccessToken);

        using var me = await client.GetAsync(new Uri("/test/auth/me", UriKind.Relative), ct);
        me.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Ephemeral_keys_differ_between_processes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var issuer = new EphemeralKeyFactory();
        await using var other = new EphemeralKeyFactory();
        using var issuerClient = issuer.CreateClient();
        using var otherClient = other.CreateClient();

        using var tokenResponse = await issuerClient.PostAsJsonAsync("/api/auth/token", new { username = "guest1", password = AuthApiFactory.GuestPassword }, ct);
        var token = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>(AuthApiFactory.JsonOptions, ct);
        otherClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.AccessToken);

        using var me = await otherClient.GetAsync(new Uri("/test/auth/me", UriKind.Relative), ct);
        me.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>Production, no signing key, GenerateEphemeralKey on: the compose configuration (F-40).</summary>
    private sealed class EphemeralKeyFactory : AuthApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseEnvironment("Production")
                .UseSetting("Jwt:SigningKey", string.Empty)
                .UseSetting("Jwt:GenerateEphemeralKey", "true");
        }
    }
}
