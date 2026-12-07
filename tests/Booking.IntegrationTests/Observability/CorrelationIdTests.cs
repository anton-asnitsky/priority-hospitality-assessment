using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Api.Observability;
using Booking.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;

namespace Booking.IntegrationTests.Observability;

/// <summary>F-42 (B-05): X-Correlation-ID is accepted or generated, echoed, logged on every line and audited.</summary>
[Collection(PostgresTestGroup.Name)]
public sealed class CorrelationIdTests(PostgresFixture database) : IDisposable
{
    private readonly CapturingFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Missing_id_is_generated_as_a_uuid_v7_and_echoed()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);

        var id = Guid.Parse(response.Headers.GetValues(CorrelationId.HeaderName).Single());
        id.Version.ShouldBe(7);
    }

    [Fact]
    public async Task Valid_inbound_id_is_echoed_unchanged()
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/rooms/availability?checkIn=2027-01-01&checkOut=2027-01-02");
        request.Headers.Add(CorrelationId.HeaderName, "smoke-Test-42");

        using var response = await client.SendAsync(request, Ct);

        response.Headers.GetValues(CorrelationId.HeaderName).Single().ShouldBe("smoke-Test-42");
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("semi;colon")]
    [InlineData("<script>")]
    [InlineData("a-very-long-id-that-goes-past-the-sixty-four-character-limit-of-the-api")]
    public async Task Invalid_inbound_id_is_replaced(string inbound)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.TryAddWithoutValidation(CorrelationId.HeaderName, inbound);

        using var response = await client.SendAsync(request, Ct);

        var echoed = response.Headers.GetValues(CorrelationId.HeaderName).Single();
        echoed.ShouldNotBe(inbound);
        Guid.Parse(echoed).Version.ShouldBe(7);
    }

    [Theory]
    [InlineData("abc\n")]
    [InlineData("abc\r\n")]
    [InlineData("")]
    [InlineData(null)]
    public void Ids_with_line_breaks_or_empty_are_replaced(string? inbound)
    {
        var id = CorrelationId.AcceptOrGenerate(inbound);

        id.ShouldNotBe(inbound);
        Guid.Parse(id).Version.ShouldBe(7);
    }

    [Fact]
    public async Task Error_responses_carry_the_id_too()
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/bookings/" + Guid.CreateVersion7());
        request.Headers.Add(CorrelationId.HeaderName, "error-path-1");

        using var response = await client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.GetValues(CorrelationId.HeaderName).Single().ShouldBe("error-path-1");
    }

    [Fact]
    public async Task Every_log_event_of_a_request_carries_the_id_and_the_request_line_has_no_query_string()
    {
        using var client = _factory.CreateClient();
        var id = "log-" + Guid.NewGuid().ToString("N")[..12];
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/rooms/availability?checkIn=2027-02-01&checkOut=2027-02-03");
        request.Headers.Add(CorrelationId.HeaderName, id);

        using var response = await client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var events = _factory.Events.Where(e => Property(e, CorrelationId.PropertyName) == id).ToList();
        var requestLine = events.ShouldHaveSingleItem(); // only the summary line: nothing else logs on this path
        Property(requestLine, "RequestPath").ShouldBe("/api/rooms/availability");
        requestLine.RenderMessage(CultureInfo.InvariantCulture).ShouldNotContain("checkIn");
        Property(requestLine, "service.name").ShouldBe(LoggingSetup.ServiceName);
    }

    [Fact]
    public async Task Audit_row_stores_the_request_correlation_id()
    {
        using var client = await _factory.CreateClientAsAsync("guest1");
        var id = "audit-" + Guid.NewGuid().ToString("N")[..12];
        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/bookings")
        {
            Content = JsonContent.Create(new { roomId = 12, checkIn = day.AddDays(520), checkOut = day.AddDays(522) }),
        };
        request.Headers.Add(CorrelationId.HeaderName, id);

        using var response = await client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var booking = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid().ToString();
        await using var context = database.CreateAppContext();
        var entry = await context.AuditLog.AsNoTracking().SingleAsync(e => e.EntityType == "Booking" && e.EntityId == booking, Ct);
        entry.CorrelationId.ShouldBe(id);
    }

    private static string? Property(LogEvent logEvent, string name) =>
        logEvent.Properties.TryGetValue(name, out var value) && value is ScalarValue { Value: var scalar } ? scalar?.ToString() : null;

    /// <summary>The API on the test database with a Serilog sink that records every event.</summary>
    private sealed class CapturingFactory(PostgresFixture database) : BookingApiFactory(database)
    {
        private readonly CapturingSink _sink = new();

        public IReadOnlyCollection<LogEvent> Events => _sink.Events;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddSingleton<ILogEventSink>(_sink));
        }
    }

    private sealed class CapturingSink : ILogEventSink
    {
        private readonly ConcurrentQueue<LogEvent> _events = new();

        public IReadOnlyCollection<LogEvent> Events => _events;

        public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
    }
}
