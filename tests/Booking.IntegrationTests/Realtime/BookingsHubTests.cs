using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Booking.Api.Realtime;
using Booking.Infrastructure.Persistence;
using Booking.IntegrationTests.Auth;
using Booking.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Booking.IntegrationTests.Realtime;

/// <summary>
/// F-66 (B-13): the SignalR hub <c>/hubs/bookings</c> against real PostgreSQL, messaging off (the core stack pushes in
/// process after the commit). Authorisation per guest (T-23), the query-string token on the hub path only (T-24,
/// RR-08), the per-user connection cap and the close on token expiry (T-26).
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class BookingsHubTests(PostgresFixture database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_booking_change_reaches_its_guest_and_staff_but_not_other_guests()
    {
        using var api = new HubApiFactory(database);
        await using var guest1 = await HubClient.ConnectAsync(api, await TokenAsync(api, "guest1"));
        await using var guest2 = await HubClient.ConnectAsync(api, await TokenAsync(api, "guest2"));
        await using var staff = await HubClient.ConnectAsync(api, await TokenAsync(api, "staff"));
        await using var admin = await HubClient.ConnectAsync(api, await TokenAsync(api, "admin"));
        using var client = await api.CreateClientAsAsync("guest1");

        var id = await BookAsync(client, 2, D(140), D(142));
        (await guest1.NextAsync(id)).ShouldBe(new BookingStatusChangedMessage(id, "Confirmed", 1));
        (await staff.NextAsync(id)).ShouldBe(new BookingStatusChangedMessage(id, "Confirmed", 1));
        (await admin.NextAsync(id)).ShouldBe(new BookingStatusChangedMessage(id, "Confirmed", 1));

        // The push follows the commit: a client that re-reads the moment it hears about the change sees it.
        var cancelling = client.DeleteAsync(new Uri($"/api/bookings/{id}", UriKind.Relative), Ct);
        (await guest1.NextAsync(id)).ShouldBe(new BookingStatusChangedMessage(id, "Cancelled", 2));
        using (var reader = await api.CreateClientAsAsync("staff"))
        {
            var reread = await reader.GetFromJsonAsync<JsonElement>(new Uri($"/api/bookings/{id}", UriKind.Relative), Ct);
            reread.GetProperty("status").GetString().ShouldBe("Cancelled");
        }

        using (var cancelled = await cancelling)
        {
            cancelled.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await staff.NextAsync(id)).ShouldBe(new BookingStatusChangedMessage(id, "Cancelled", 2));

        // Nothing about guest1's booking ever reaches guest2 (T-23).
        await Task.Delay(500, Ct);
        guest2.Received.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_change_of_dates_is_pushed_with_the_next_version()
    {
        using var api = new HubApiFactory(database);
        await using var guest1 = await HubClient.ConnectAsync(api, await TokenAsync(api, "guest1"));
        using var client = await api.CreateClientAsAsync("guest1");

        var id = await BookAsync(client, 2, D(145), D(147));
        (await guest1.NextAsync(id)).Version.ShouldBe(1);
        using (var changed = await client.PutAsJsonAsync($"/api/bookings/{id}", new { roomId = 2, checkIn = D(145), checkOut = D(148) }, Ct))
        {
            changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await guest1.NextAsync(id)).ShouldBe(new BookingStatusChangedMessage(id, "Confirmed", 2));
    }

    [Fact]
    public async Task The_hub_needs_a_valid_token()
    {
        using var api = new HubApiFactory(database);
        using var http = api.CreateClient();

        using var anonymous = await http.PostAsync(new Uri("/hubs/bookings/negotiate?negotiateVersion=1", UriKind.Relative), null, Ct);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        using var forged = await http.PostAsync(
            new Uri($"/hubs/bookings/negotiate?negotiateVersion=1&access_token={Forge("Guest", SeedData.DemoGuest1Id, DateTime.UtcNow.AddMinutes(5), TestKeys.NewPem(ECCurve.NamedCurves.nistP256))}", UriKind.Relative),
            null,
            Ct);
        forged.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        await Should.ThrowAsync<HttpRequestException>(() => HubClient.ConnectAsync(api, "not-a-token"));
    }

    [Fact]
    public async Task The_query_string_token_is_accepted_on_the_hub_path_only()
    {
        using var api = new HubApiFactory(database);
        using var http = api.CreateClient();
        var token = await TokenAsync(api, "guest1");

        using var negotiate = await http.PostAsync(new Uri($"/hubs/bookings/negotiate?negotiateVersion=1&access_token={token}", UriKind.Relative), null, Ct);
        negotiate.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await negotiate.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("availableTransports").EnumerateArray().Select(t => t.GetProperty("transport").GetString())
            .ShouldBe(["WebSockets"], "WebSockets only, so the per-user cap counts connections (T-26)");

        // The REST API never reads a token from the URL, where logs and the Referer would keep it (T-24).
        using var api401 = await http.GetAsync(new Uri($"/api/guests/{SeedData.DemoGuest1Id}/bookings?access_token={token}", UriKind.Relative), Ct);
        api401.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_user_may_hold_only_a_few_connections_at_once()
    {
        using var api = new HubApiFactory(database, maxConnections: 2);
        var token = await TokenAsync(api, "guest1");
        await using var first = await HubClient.ConnectAsync(api, token);
        await using var second = await HubClient.ConnectAsync(api, token);

        var error = await Should.ThrowAsync<HttpRequestException>(() => HubClient.ConnectAsync(api, token));
        error.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        // Another user is not affected, and a closed connection frees its place.
        await using var other = await HubClient.ConnectAsync(api, await TokenAsync(api, "guest2"));
        await first.DisposeAsync();
        await using var third = await ConnectWhenFreeAsync(api, token);
        third.State.ShouldBe(HubConnectionState.Connected);
    }

    [Fact]
    public async Task The_connection_closes_when_its_token_expires()
    {
        using var api = new HubApiFactory(database);
        var token = Forge("Guest", SeedData.DemoGuest1Id, DateTime.UtcNow.AddSeconds(3), TestKeys.IssuerPem);
        await using var guest = await HubClient.ConnectAsync(api, token);
        guest.State.ShouldBe(HubConnectionState.Connected);

        (await guest.Closed.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_guest_token_without_a_guest_id_gets_no_connection()
    {
        using var api = new HubApiFactory(database);
        var token = Forge("Guest", guestId: null, DateTime.UtcNow.AddMinutes(5), TestKeys.IssuerPem);
        await using var guest = await HubClient.ConnectAsync(api, token, expectOpen: false);

        (await guest.Closed.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct)).ShouldBeTrue();
    }

    /// <summary>The server frees a closed connection's place a moment after the client has gone.</summary>
    private static async Task<HubClient> ConnectWhenFreeAsync(HubApiFactory api, string token)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await HubClient.ConnectAsync(api, token);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests && attempt < 50)
            {
                await Task.Delay(100, Ct);
            }
        }
    }

    /// <summary>A date <paramref name="days"/> after today; 140..148 is used by no other test (the horizon is 18 months).</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static async Task<Guid> BookAsync(HttpClient client, int roomId, string checkIn, string checkOut)
    {
        using var response = await client.PostAsJsonAsync("/api/bookings", new { roomId, checkIn, checkOut }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    internal static async Task<string> TokenAsync(WebApplicationFactory<Program> api, string username)
    {
        using var http = api.CreateClient();
        using var response = await http.PostAsJsonAsync("/api/auth/token", new { username, password = $"{username}-demo" }, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("accessToken").GetString()!;
    }

    private static string Forge(string role, Guid? guestId, DateTime expires, string pem)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(pem);
        var claims = new Dictionary<string, object> { ["sub"] = Guid.CreateVersion7().ToString(), ["role"] = role };
        if (guestId is { } id)
        {
            claims["guest_id"] = id.ToString();
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "priority-hospitality-mock-issuer",
            Audience = "priority-hospitality-api",
            IssuedAt = DateTime.UtcNow.AddMinutes(-1),
            NotBefore = DateTime.UtcNow.AddMinutes(-1),
            Expires = expires,
            Claims = claims,
            SigningCredentials = new SigningCredentials(
                new ECDsaSecurityKey(ecdsa) { CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false } },
                SecurityAlgorithms.EcdsaSha256),
        });
    }

    private sealed class HubApiFactory(PostgresFixture database, int maxConnections = 5) : BookingApiFactory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            // A known key, so tests can forge short-lived and malformed tokens.
            builder.UseSetting("Jwt:SigningKey", TestKeys.IssuerPem);
            builder.UseSetting("Realtime:MaxConnectionsPerUser", maxConnections.ToString(CultureInfo.InvariantCulture));
        }
    }
}

/// <summary>
/// A SignalR client over the test server's WebSocket, sending the token the way a browser must: as <c>access_token</c>
/// in the query string of the upgrade request (the negotiate request carries it as a header, like the JS client).
/// </summary>
internal sealed class HubClient : IAsyncDisposable
{
    private readonly HubConnection _connection;
    private readonly ConcurrentQueue<BookingStatusChangedMessage> _received = new();
    private readonly SemaphoreSlim _signal = new(0);

    private HubClient(HubConnection connection)
    {
        _connection = connection;
        _connection.On<BookingStatusChangedMessage>("BookingStatusChanged", message =>
        {
            _received.Enqueue(message);
            _signal.Release();
        });
        _connection.Closed += _ =>
        {
            Closed.TrySetResult(true);
            return Task.CompletedTask;
        };
    }

    public TaskCompletionSource<bool> Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public HubConnectionState State => _connection.State;

    public IReadOnlyCollection<BookingStatusChangedMessage> Received => [.. _received];

    public static async Task<HubClient> ConnectAsync(WebApplicationFactory<Program> api, string token, bool expectOpen = true)
    {
        var server = api.Server;
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, BookingsHub.Path), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.WebSocketFactory = async (context, cancellationToken) =>
                {
                    var uri = new UriBuilder(context.Uri);
                    uri.Query = $"{uri.Query.TrimStart('?')}&access_token={Uri.EscapeDataString(token)}".TrimStart('&');
                    var client = server.CreateWebSocketClient();
                    try
                    {
                        return await client.ConnectAsync(uri.Uri, cancellationToken);
                    }
                    catch (InvalidOperationException ex) when (ex.Message.Contains("429", StringComparison.Ordinal))
                    {
                        throw new HttpRequestException(ex.Message, ex, HttpStatusCode.TooManyRequests);
                    }
                };
            })
            .Build();
        var hub = new HubClient(connection);
        await connection.StartAsync(TestContext.Current.CancellationToken);
        if (expectOpen)
        {
            connection.State.ShouldBe(HubConnectionState.Connected);
        }

        return hub;
    }

    /// <summary>The next message about <paramref name="bookingId"/>, within 10 s.</summary>
    public async Task<BookingStatusChangedMessage> NextAsync(Guid bookingId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            await _signal.WaitAsync(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);
            while (_received.TryPeek(out var head))
            {
                _received.TryDequeue(out _);
                if (head.BookingId == bookingId)
                {
                    return head;
                }
            }
        }

        throw new TimeoutException($"No push about booking {bookingId} within 10 s.");
    }

    public async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync();
        _signal.Dispose();
    }
}
