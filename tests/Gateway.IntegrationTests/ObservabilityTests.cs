using System.Diagnostics;
using BuildingBlocks.Observability;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Gateway.IntegrationTests;

/// <summary>F-64 (ADR 0012 sections 1 and 3): the export switch and the query redaction of the shared setup.</summary>
public sealed class ObservabilityTests : IAsyncLifetime
{
    private FakeUpstream _upstream = null!;

    public async ValueTask InitializeAsync() => _upstream = await FakeUpstream.StartAsync();

    public async ValueTask DisposeAsync() => await _upstream.DisposeAsync();

    [Fact]
    public void Without_an_otlp_endpoint_nothing_is_exported()
    {
        using var factory = new GatewayFactory(_upstream);

        factory.Services.GetService<TracerProvider>().ShouldBeNull();
        factory.Services.GetService<MeterProvider>().ShouldBeNull();
    }

    [Fact]
    public void With_an_otlp_endpoint_traces_and_metrics_are_exported()
    {
        using var factory = new GatewayFactory(_upstream, GatewayFactory.Settings((PlatformObservability.EndpointVariable, "http://127.0.0.1:4317")));

        factory.Services.GetService<TracerProvider>().ShouldNotBeNull();
        factory.Services.GetService<MeterProvider>().ShouldNotBeNull();
    }

    [Fact]
    public async Task With_the_sdk_on_an_inbound_traceparent_is_still_not_trusted()
    {
        const string forged = "4bf92f3577b34da6a3ce929d0e0e4736";
        using var factory = new GatewayFactory(_upstream, GatewayFactory.Settings((PlatformObservability.EndpointVariable, "http://127.0.0.1:4317")));
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/rooms/availability", UriKind.Relative));
        request.Headers.Add("traceparent", $"00-{forged}-00f067aa0ba902b7-01");
        request.Headers.Add("tracestate", "forged=1");
        request.Headers.Add("baggage", "correlation.id=forged");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
        var headers = _upstream.Received.Single().Headers;
        headers.ShouldContainKey("traceparent");
        headers["traceparent"].ShouldNotContain(forged);
        headers.ShouldNotContainKey("baggage");
        headers.ShouldNotContainKey("tracestate");
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("not a uri", null)]
    [InlineData("http://otel-collector:4317", "http://otel-collector:4317/")]
    public void The_endpoint_must_be_an_absolute_uri(string value, string? expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [PlatformObservability.EndpointVariable] = value })
            .Build();

        PlatformObservability.OtlpEndpoint(configuration)?.ToString().ShouldBe(expected);
    }

    [Theory]
    [InlineData("/api/auth/token", true)]
    [InlineData("/hubs/bookings", true)]
    [InlineData("/api/rooms/availability", false)]
    public void Query_strings_of_sign_in_and_hub_routes_are_not_recorded(string path, bool dropped)
    {
        using var activity = new Activity("test");
        activity.SetTag("url.query", "access_token=secret");
        activity.SetTag("url.full", $"http://gateway{path}?access_token=secret");
        var context = new DefaultHttpContext();
        context.Request.Path = path;

        PlatformObservability.DropSensitiveQuery(activity, context.Request);

        (activity.GetTagItem("url.query") is null).ShouldBe(dropped);
        (activity.GetTagItem("url.full") is null).ShouldBe(dropped);
    }
}
