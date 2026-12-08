using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pricing.Api.Application;
using Pricing.Api.Domain;
using Pricing.Api.Infrastructure.Auth;

namespace Pricing.IntegrationTests;

/// <summary>
/// pricing-api on the fixture's database. <paramref name="occupancy"/> also switches on the occupancy rule, the
/// RabbitMQ consumer and the inventory sync, with booking-api replaced by <see cref="FakeInventory"/>. <paramref name="members"/>
/// (F-71) switches on the loyalty rule, the consumer and token validation, with booking-api's JWKS replaced by
/// <see cref="TestTokens"/>' public key (the real HTTP client, only its handler is a stub).
/// <paramref name="startHost"/> false builds the host but holds it before start-up, to check start-up validation
/// deterministically (a failed start can surface as <c>ObjectDisposedException</c> from the deferred host instead).
/// </summary>
/// <remarks>
/// With minimal hosting, <c>Program</c> keeps running on its own thread after the host is built and calls
/// <c>RunAsync</c> itself, so not starting the host from the test is not enough: <see cref="HeldLifetime"/> makes
/// that start wait until the factory is disposed. The host then never reaches <c>IStartupValidator</c> or hosted
/// services on its own, and disposal always takes the "not started" path of <c>Host.StopAsync</c>.
/// </remarks>
public sealed class PricingApiFactory(
    PricingFixture fixture, bool occupancy = false, IReadOnlyDictionary<string, string>? settings = null, bool startHost = true, bool members = false)
    : WebApplicationFactory<Program>
{
    protected override IHost CreateHost(IHostBuilder builder)
    {
        if (startHost)
        {
            return base.CreateHost(builder);
        }

        ArgumentNullException.ThrowIfNull(builder);
        return builder.Build();
    }

    public FakeInventory Inventory { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Production");
        builder.UseSetting("ConnectionStrings:PricingDb", fixture.AppConnectionString);
        if (occupancy)
        {
            builder.UseSetting("Pricing:Occupancy:Enabled", "true");
            builder.UseSetting("RabbitMq:Host", fixture.BrokerHost);
            builder.UseSetting("RabbitMq:Port", fixture.BrokerPort.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("RabbitMq:Username", "pricing");
            builder.UseSetting("RabbitMq:Password", PricingFixture.PricingBrokerPassword);
            builder.UseSetting("BookingApi:ClientSecret", "test-only-secret");
            builder.UseSetting("BookingApi:InventoryRetry", "00:00:01");
            builder.ConfigureTestServices(services => services.AddScoped<IRoomInventorySource>(_ => Inventory));
        }

        if (members)
        {
            builder.UseSetting("Pricing:Loyalty:Enabled", "true");
            builder.UseSetting("RabbitMq:Host", fixture.BrokerHost);
            builder.UseSetting("RabbitMq:Port", fixture.BrokerPort.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("RabbitMq:Username", "pricing");
            builder.UseSetting("RabbitMq:Password", PricingFixture.PricingBrokerPassword);
            builder.UseSetting("Jwt:JwksUrl", "http://booking-api.test/.well-known/jwks.json");
            builder.ConfigureTestServices(services =>
                services.AddHttpClient(SigningKeyCache.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new JwksHandler()));
        }

        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
        {
            builder.UseSetting(key, value);
        }

        if (!startHost)
        {
            builder.ConfigureTestServices(services => services.AddSingleton<IHostLifetime>(new HeldLifetime()));
        }
    }

    /// <summary>Serves the test key set, as booking-api's <c>/.well-known/jwks.json</c> does.</summary>
    private sealed class JwksHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(request.RequestUri?.AbsolutePath == "/.well-known/jwks.json"
                ? new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent(TestTokens.Jwks, System.Text.Encoding.UTF8, "application/json"),
                }
                : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    /// <summary>Holds <c>Host.StartAsync</c> until the application stops, which disposing the factory requests.</summary>
    private sealed class HeldLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) =>
            Task.Delay(Timeout.Infinite, cancellationToken);

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

/// <summary>booking-api's /internal/rooms: the Grand Hotel's seed (4 rooms of each type) unless changed.</summary>
public sealed class FakeInventory : IRoomInventorySource
{
    private volatile IReadOnlyList<InventoryRoom> _rooms =
    [
        .. Enumerable.Range(1, 4).Select(id => new InventoryRoom(id, 1, "Standard", "Active")),
        .. Enumerable.Range(5, 4).Select(id => new InventoryRoom(id, 1, "Deluxe", "Active")),
        .. Enumerable.Range(9, 4).Select(id => new InventoryRoom(id, 1, "Suite", "Active")),
    ];

    private int _failuresLeft;

    public int Calls { get; private set; }

    public void Set(IReadOnlyList<InventoryRoom> rooms) => _rooms = rooms;

    public void FailNext(int times) => _failuresLeft = times;

    public Task<IReadOnlyList<InventoryRoom>> ListAsync(CancellationToken cancellationToken)
    {
        Calls++;
        if (_failuresLeft > 0)
        {
            _failuresLeft--;
            throw new HttpRequestException("booking-api unavailable (test)");
        }

        return Task.FromResult(_rooms);
    }
}
