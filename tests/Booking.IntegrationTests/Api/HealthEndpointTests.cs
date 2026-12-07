using System.Net;
using Booking.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace Booking.IntegrationTests.Api;

[Collection(PostgresTestGroup.Name)]
public class HealthEndpointTests(PostgresFixture database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_report_healthy_with_the_database_up(string path)
    {
        await using var factory = new BookingApiFactory(database);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldBe("Healthy");
    }

    [Fact]
    public async Task Readiness_fails_without_details_when_the_database_is_unreachable_and_liveness_stays_up() =>
        await AssertNotReadyAsync("Host=127.0.0.1;Port=1;Database=booking;Username=booking_app;Password=unused;Timeout=2");

    [Fact]
    public async Task Readiness_fails_when_the_database_is_up_but_has_no_booking_schema()
    {
        // booking_app can connect to it, but no migration ran there.
        var unmigrated = await database.CreateEmptyDatabaseAsync("readiness_unmigrated", Ct);
        await using (var connection = new NpgsqlConnection(unmigrated))
        {
            await connection.OpenAsync(Ct); // reachable: readiness must fail on the schema, not the connection
        }

        await AssertNotReadyAsync(unmigrated);
    }

    private static async Task AssertNotReadyAsync(string connectionString)
    {
        await using var factory = new ConnectionStringFactory(connectionString);
        using var client = factory.CreateClient();

        using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);
        using var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);

        ready.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await ready.Content.ReadAsStringAsync(Ct)).ShouldBe("Unhealthy");
        live.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    /// <summary>The API with its own connection string (port 1 of the loopback refuses at once).</summary>
    private sealed class ConnectionStringFactory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.UseSetting("ConnectionStrings:BookingDb", connectionString);
    }
}
