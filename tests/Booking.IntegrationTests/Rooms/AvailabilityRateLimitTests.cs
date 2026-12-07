using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Booking.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;

namespace Booking.IntegrationTests.Rooms;

/// <summary>
/// F-46 (B-18, ADR 0016 policy <c>availability-search</c>): anonymous search is limited per client IP and signed-in
/// search per user, with 429 + <c>Retry-After</c>; only a trusted proxy may name the client IP.
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class AvailabilityRateLimitTests(PostgresFixture database)
{
    private const string ProxyIp = "172.28.250.10";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Anonymous_search_past_the_limit_gets_429_with_retry_after()
    {
        using var factory = new LimitedFactory(database, anonymousLimit: 3, userLimit: 5, trustProxy: false);
        using var client = factory.CreateClient();

        for (var i = 0; i < 3; i++)
        {
            using var allowed = await SearchAsync(client);
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var rejected = await SearchAsync(client);

        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var retryAfter = int.Parse(rejected.Headers.GetValues("Retry-After").Single(), CultureInfo.InvariantCulture);
        retryAfter.ShouldBeInRange(1, 60);
        rejected.Headers.Contains("X-Correlation-ID").ShouldBeTrue();
        var problem = await rejected.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("status").GetInt32().ShouldBe(429);
        problem.GetProperty("code").GetString().ShouldBe("rate_limited");
        problem.GetProperty("traceId").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task A_rejection_is_logged_with_the_policy_and_a_hashed_client_only()
    {
        using var factory = new LimitedFactory(database, anonymousLimit: 1, userLimit: 1, trustProxy: false);
        using var client = factory.CreateClient();

        await ExhaustAsync(client, 1);

        var rejection = factory.Events.Single(e => e.Level == LogEventLevel.Warning && e.MessageTemplate.Text.StartsWith("Rate limit", StringComparison.Ordinal));
        rejection.Properties["Policy"].ToString().ShouldBe("\"availability-search\"");
        var hash = rejection.Properties["ClientHash"].ToString().Trim('"');
        hash.Length.ShouldBe(12);
        rejection.RenderMessage(CultureInfo.InvariantCulture).ShouldNotContain(ProxyIp);
        // Keyed: hashing candidate addresses offline does not find the client.
        foreach (var candidate in new[] { ProxyIp, $"ip:{ProxyIp}" })
        {
            hash.ShouldNotBe(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(candidate)))[..12]);
        }
    }

    [Fact]
    public async Task Retry_after_follows_the_configured_window()
    {
        using var factory = new LimitedFactory(database, anonymousLimit: 1, userLimit: 1, trustProxy: false, windowSeconds: 120);
        using var client = factory.CreateClient();
        using var allowed = await SearchAsync(client);

        using var rejected = await SearchAsync(client);

        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Headers.GetValues("Retry-After").Single().ShouldBe("120");
    }

    [Fact]
    public async Task A_signed_in_user_has_their_own_higher_limit()
    {
        using var factory = new LimitedFactory(database, anonymousLimit: 2, userLimit: 4, trustProxy: false);
        using var anonymous = factory.CreateClient();
        using var guest = await factory.CreateClientAsAsync("guest1");
        await ExhaustAsync(anonymous, 2);

        for (var i = 0; i < 4; i++)
        {
            using var allowed = await SearchAsync(guest);
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var rejected = await SearchAsync(guest);
        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task The_limit_covers_only_the_search()
    {
        using var factory = new LimitedFactory(database, anonymousLimit: 1, userLimit: 1, trustProxy: false);
        using var client = factory.CreateClient();
        await ExhaustAsync(client, 1);

        using var health = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);
        using var token = await client.PostAsJsonAsync("/api/auth/token", new { username = "guest1", password = "guest1-demo" }, Ct);

        health.StatusCode.ShouldBe(HttpStatusCode.OK);
        token.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Behind_the_trusted_proxy_each_browser_address_has_its_own_bucket()
    {
        using var factory = new LimitedFactory(database, anonymousLimit: 2, userLimit: 5, trustProxy: true);
        using var client = factory.CreateClient();
        await ExhaustAsync(client, 2, forwardedFor: "198.51.100.7");

        using var other = await SearchAsync(client, forwardedFor: "198.51.100.8");
        using var same = await SearchAsync(client, forwardedFor: "198.51.100.7");

        other.StatusCode.ShouldBe(HttpStatusCode.OK);
        same.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task A_forwarded_address_from_an_untrusted_peer_is_ignored()
    {
        // No trusted proxy configured (the default): rotating X-Forwarded-For cannot escape the peer's bucket (T-06).
        using var factory = new LimitedFactory(database, anonymousLimit: 2, userLimit: 5, trustProxy: false);
        using var client = factory.CreateClient();
        await ExhaustAsync(client, 2, forwardedFor: "198.51.100.7");

        using var spoofed = await SearchAsync(client, forwardedFor: "198.51.100.9");

        spoofed.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Only_the_last_hop_is_believed_from_the_trusted_proxy()
    {
        // ForwardLimit = 1: a client-supplied left-hand value cannot pick another bucket even through the proxy.
        using var factory = new LimitedFactory(database, anonymousLimit: 2, userLimit: 5, trustProxy: true);
        using var client = factory.CreateClient();
        await ExhaustAsync(client, 2, forwardedFor: "198.51.100.7");

        using var chained = await SearchAsync(client, forwardedFor: "203.0.113.50, 198.51.100.7");

        chained.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    private static async Task ExhaustAsync(HttpClient client, int limit, string? forwardedFor = null)
    {
        for (var i = 0; i < limit; i++)
        {
            using var allowed = await SearchAsync(client, forwardedFor);
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var rejected = await SearchAsync(client, forwardedFor);
        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    private static Task<HttpResponseMessage> SearchAsync(HttpClient client, string? forwardedFor = null)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var url = $"/api/rooms/availability?checkin={today.AddDays(200):yyyy-MM-dd}&checkout={today.AddDays(201):yyyy-MM-dd}";
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(url, UriKind.Relative));
        if (forwardedFor is not null)
        {
            request.Headers.Add("X-Forwarded-For", forwardedFor);
        }

        return SendAsync(client, request);

        static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request)
        {
            using (request)
            {
                return await client.SendAsync(request, Ct);
            }
        }
    }

    /// <summary>
    /// Small limits, and every request arrives from <see cref="ProxyIp"/> (TestServer has no TCP peer), which is
    /// trusted only when <paramref name="trustProxy"/> is set.
    /// </summary>
    private sealed class LimitedFactory(PostgresFixture database, int anonymousLimit, int userLimit, bool trustProxy, int windowSeconds = 60)
        : BookingApiFactory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("RateLimiting:AvailabilitySearch:AnonymousPermitLimit", anonymousLimit.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("RateLimiting:AvailabilitySearch:UserPermitLimit", userLimit.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("RateLimiting:AvailabilitySearch:WindowSeconds", windowSeconds.ToString(CultureInfo.InvariantCulture));
            if (trustProxy)
            {
                builder.UseSetting("ForwardedHeaders:KnownProxies:0", ProxyIp);
            }

            builder.ConfigureServices(services => services.AddTransient<IStartupFilter, PeerAddressFilter>());
            builder.ConfigureTestServices(services => services.AddSingleton<ILogEventSink>(_sink));
        }

        private readonly CapturingSink _sink = new();

        public IReadOnlyCollection<LogEvent> Events => _sink.Events;
    }

    private sealed class CapturingSink : ILogEventSink
    {
        private readonly ConcurrentQueue<LogEvent> _events = new();

        public IReadOnlyCollection<LogEvent> Events => _events;

        public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
    }

    private sealed class PeerAddressFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((HttpContext context, RequestDelegate nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(ProxyIp);
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
