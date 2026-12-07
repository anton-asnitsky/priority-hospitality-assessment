using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;

namespace Booking.IntegrationTests.Auth;

/// <summary>ADR 0014 section 1: the API refuses to start with a weak or the documented dev signing key outside Development.</summary>
public class StartupGuardTests
{
    [Theory]
    [InlineData("Production", "dev-only-not-a-secret-change-me-32bytes!")]
    [InlineData("Production", "")]
    [InlineData("Development", "too-short")]
    public void Weak_or_development_key_stops_startup(string environment, string signingKey)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment(environment)
            .UseSetting("Jwt:SigningKey", signingKey));

        Should.Throw<OptionsValidationException>(() => factory.CreateClient()).Message.ShouldContain("SigningKey");
    }

    [Fact]
    public void Strong_key_starts_in_production()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .UseSetting("Jwt:SigningKey", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48))));

        using var client = factory.CreateClient();
        client.ShouldNotBeNull();
    }
}
