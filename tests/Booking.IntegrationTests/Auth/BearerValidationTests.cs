using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Booking.Application.Security;
using Booking.Infrastructure.Persistence;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Booking.IntegrationTests.Auth;

/// <summary>Deny-by-default, JWT validation (ADR 0014 section 2) and role policies.</summary>
public class BearerValidationTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Endpoint_without_attributes_requires_a_token()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/test/auth/me", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldStartWith("Bearer");
        await ShouldBeProblemAsync(response, "unauthorized");
    }

    [Fact]
    public async Task Valid_token_identifies_the_caller()
    {
        using var client = await factory.CreateClientAsAsync("guest1", AuthApiFactory.GuestPassword);

        var me = await client.GetFromJsonAsync<ProbeResponse>(new Uri("/test/auth/me", UriKind.Relative), AuthApiFactory.JsonOptions, Ct);

        me!.Role.ShouldBe(UserRole.Guest);
        me.GuestId.ShouldBe(SeedData.DemoGuest1Id);
        me.UserId.ShouldNotBeNull();
    }

    [Fact]
    public async Task Guest_is_forbidden_on_a_staff_endpoint()
    {
        using var client = await factory.CreateClientAsAsync("guest1", AuthApiFactory.GuestPassword);

        using var response = await client.GetAsync(new Uri("/test/auth/staff", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await ShouldBeProblemAsync(response, "forbidden");
    }

    [Fact]
    public async Task Staff_passes_the_staff_policy()
    {
        using var client = await factory.CreateClientAsAsync("staff", "staff-demo");

        using var response = await client.GetAsync(new Uri("/test/auth/staff", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    public static TheoryData<string> InvalidTokens => new()
    {
        Forge(issuer: "someone-else"),
        Forge(audience: "booking-internal"),
        Forge(expires: DateTime.UtcNow.AddMinutes(-5)),
        Forge(key: TestKeys.NewPem(ECCurve.NamedCurves.nistP256)),
        ForgeHs256(),
        Unsigned(),
        "not-a-jwt",
    };

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task Invalid_tokens_are_rejected(string token)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.GetAsync(new Uri("/test/auth/me", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldContain("invalid_token");
    }

    [Fact]
    public async Task Forged_token_with_the_right_parameters_is_accepted()
    {
        // Control case for the theory above: only the varied parameter makes those tokens invalid.
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Forge());

        using var response = await client.GetAsync(new Uri("/test/auth/me", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Unknown_route_is_401_for_anonymous_and_404_with_a_token()
    {
        using var anonymous = factory.CreateClient();
        using var signedIn = await factory.CreateClientAsAsync("guest1", AuthApiFactory.GuestPassword);
        var unknown = new Uri("/api/does-not-exist", UriKind.Relative);

        using var denied = await anonymous.GetAsync(unknown, Ct);
        using var missing = await signedIn.GetAsync(unknown, Ct);

        denied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        missing.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task Jwks_publishes_only_the_public_key_that_verifies_issued_tokens()
    {
        // F-50: the gateway validates tokens from this document and holds no secret (ADR 0014).
        using var client = factory.CreateClient();
        using var signedIn = await factory.CreateClientAsAsync("guest1", AuthApiFactory.GuestPassword);
        var token = signedIn.DefaultRequestHeaders.Authorization!.Parameter!;

        using var response = await client.GetAsync(new Uri("/.well-known/jwks.json", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.Public.ShouldBeTrue();
        var json = await response.Content.ReadAsStringAsync(Ct);
        var key = new JsonWebKeySet(json).Keys.ShouldHaveSingleItem();
        key.Kty.ShouldBe("EC");
        key.Crv.ShouldBe("P-256");
        key.Alg.ShouldBe("ES256");
        key.HasPrivateKey.ShouldBeFalse();
        json.ShouldNotContain("\"d\"");
        var header = new JsonWebToken(token);
        header.Alg.ShouldBe("ES256");
        header.Kid.ShouldBe(key.Kid);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = "priority-hospitality-mock-issuer",
            ValidAudience = "priority-hospitality-api",
            IssuerSigningKey = key,
        });
        result.IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task Health_endpoints_stay_anonymous()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static string Forge(
        string issuer = "priority-hospitality-mock-issuer",
        string audience = "priority-hospitality-api",
        DateTime? expires = null,
        string? key = null)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(key ?? TestKeys.IssuerPem);
        var now = DateTime.UtcNow;
        var expiry = expires ?? now.AddMinutes(10);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = expiry.AddMinutes(-30),
            NotBefore = expiry.AddMinutes(-30),
            Expires = expiry,
            Claims = new Dictionary<string, object> { ["sub"] = Guid.CreateVersion7().ToString(), ["role"] = "Admin" },
            // Uncached: the shared provider cache would keep a provider bound to this ECDsa after it is disposed.
            SigningCredentials = new SigningCredentials(
                new ECDsaSecurityKey(ecdsa) { CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false } },
                SecurityAlgorithms.EcdsaSha256),
        });
    }

    /// <summary>Algorithm confusion: HS256 with the old development secret and admin claims.</summary>
    private static string ForgeHs256() => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = "priority-hospitality-mock-issuer",
        Audience = "priority-hospitality-api",
        Expires = DateTime.UtcNow.AddMinutes(10),
        Claims = new Dictionary<string, object> { ["sub"] = Guid.CreateVersion7().ToString(), ["role"] = "Admin" },
        SigningCredentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes("dev-only-not-a-secret-change-me-32bytes!")), SecurityAlgorithms.HmacSha256),
    });

    /// <summary><c>alg: none</c> token with admin claims.</summary>
    private static string Unsigned()
    {
        static string Encode(string json) => Base64UrlEncoder.Encode(json);
        var exp = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds();
        return Encode("""{"alg":"none","typ":"JWT"}""") + "." +
               Encode($$"""{"iss":"priority-hospitality-mock-issuer","aud":"priority-hospitality-api","sub":"{{Guid.CreateVersion7()}}","role":"Admin","exp":{{exp}}}""") + ".";
    }

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, string code)
    {
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        problem.RootElement.GetProperty("code").GetString().ShouldBe(code);
        problem.RootElement.TryGetProperty("traceId", out _).ShouldBeTrue();
    }
}
