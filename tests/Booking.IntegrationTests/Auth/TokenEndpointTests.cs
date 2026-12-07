using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Booking.Api.Auth;
using Booking.Application.Security;
using Booking.Infrastructure.Persistence;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Booking.IntegrationTests.Auth;

public class TokenEndpointTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Guest_gets_a_short_lived_token_with_guest_id_and_no_personal_data()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/auth/token", new { username = "guest1", password = AuthApiFactory.GuestPassword }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl?.NoStore.ShouldBeTrue();
        using (var raw = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)))
        {
            // Contract: role is a string enum, guestId a UUID string.
            raw.RootElement.GetProperty("role").GetString().ShouldBe("Guest");
            raw.RootElement.GetProperty("guestId").GetString().ShouldBe(SeedData.DemoGuest1Id.ToString());
        }

        var body = (await response.Content.ReadFromJsonAsync<TokenResponse>(JsonOptions, Ct))!;
        body.TokenType.ShouldBe("Bearer");
        body.ExpiresIn.ShouldBe(1800);
        body.Role.ShouldBe(UserRole.Guest);
        body.GuestId.ShouldBe(SeedData.DemoGuest1Id);

        var jwt = new JsonWebToken(body.AccessToken);
        jwt.Alg.ShouldBe("ES256");
        jwt.Issuer.ShouldBe("priority-hospitality-mock-issuer");
        jwt.Audiences.ShouldBe(["priority-hospitality-api"]);
        Guid.TryParse(jwt.Subject, out _).ShouldBeTrue();
        jwt.GetClaim("guest_id").Value.ShouldBe(SeedData.DemoGuest1Id.ToString());
        jwt.GetClaim("role").Value.ShouldBe("Guest");
        (jwt.ValidTo - jwt.IssuedAt).ShouldBe(TimeSpan.FromMinutes(30));
        jwt.Id.ShouldNotBeNullOrEmpty();
        jwt.Claims.Select(claim => claim.Type).ShouldBeSubsetOf(["sub", "jti", "role", "guest_id", "iss", "aud", "iat", "nbf", "exp"]);
    }

    [Theory]
    [InlineData("staff", "staff-demo", UserRole.Staff)]
    [InlineData("admin", "admin-demo", UserRole.Admin)]
    [InlineData("GUEST2", "guest2-demo", UserRole.Guest)]
    public async Task Every_demo_user_can_sign_in(string username, string password, UserRole role)
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/auth/token", new { username, password }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = (await response.Content.ReadFromJsonAsync<TokenResponse>(JsonOptions, Ct))!;
        body.Role.ShouldBe(role);
        (body.GuestId is not null).ShouldBe(role == UserRole.Guest);
        new JsonWebToken(body.AccessToken).TryGetClaim("guest_id", out _).ShouldBe(role == UserRole.Guest);
    }

    [Theory]
    [InlineData("guest1", "wrong-password")]
    [InlineData("nobody", "guest1-demo")]
    public async Task Wrong_credentials_get_one_generic_401(string username, string password)
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/auth/token", new { username, password }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        problem.RootElement.GetProperty("code").GetString().ShouldBe("invalid_credentials");
        problem.RootElement.GetProperty("title").GetString().ShouldBe("Invalid credentials");
        problem.RootElement.TryGetProperty("traceId", out _).ShouldBeTrue();
        problem.RootElement.TryGetProperty("detail", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("", "x")]
    [InlineData("guest1", "")]
    public async Task Missing_fields_are_a_validation_error(string username, string password)
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/auth/token", new { username, password }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }
}

public class TokenRateLimitTests(StrictRateLimitApiFactory factory) : IClassFixture<StrictRateLimitApiFactory>
{
    [Fact]
    public async Task Sixth_attempt_in_a_window_is_rejected_with_retry_after()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var allowed = await client.PostAsJsonAsync("/api/auth/token", new { username = "admin", password = "wrong" }, ct);
            allowed.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var response = await client.PostAsJsonAsync("/api/auth/token", new { username = "admin", password = "admin-demo" }, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter.ShouldNotBeNull();
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        problem.RootElement.GetProperty("code").GetString().ShouldBe("rate_limited");
        problem.RootElement.TryGetProperty("traceId", out _).ShouldBeTrue();
    }
}
