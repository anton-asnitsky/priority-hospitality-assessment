using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Gateway.IntegrationTests;

/// <summary>
/// The gateway in front of a <see cref="FakeUpstream"/>. TestServer has no TCP peer, so every request appears to
/// come from <see cref="PeerIp"/>; generous limits unless a test sets its own.
/// </summary>
public sealed class GatewayFactory(FakeUpstream upstream, IReadOnlyDictionary<string, string>? settings = null) : WebApplicationFactory<Program>
{
    public const string PeerIp = "172.28.250.10";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Production");
        builder.UseSetting("ReverseProxy:Clusters:booking:Destinations:booking-api:Address", upstream.Address);
        builder.UseSetting("ReverseProxy:Clusters:booking-realtime:Destinations:booking-api:Address", upstream.Address);
        builder.UseSetting("ReverseProxy:Clusters:frontend:Destinations:frontend:Address", upstream.Address);
        builder.UseSetting("ReverseProxy:Clusters:pricing:Destinations:pricing-api:Address", upstream.Address);
        builder.UseSetting("ReverseProxy:Clusters:analytics:Destinations:analytics-api:Address", upstream.Address);
        // The fake upstream has no /health/ready for the active probe.
        builder.UseSetting("ReverseProxy:Clusters:pricing:HealthCheck:Active:Enabled", "false");
        builder.UseSetting("ReverseProxy:Clusters:analytics:HealthCheck:Active:Enabled", "false");
        builder.UseSetting("Jwt:JwksUrl", $"{upstream.Address}/.well-known/jwks.json");
        builder.UseSetting("Jwt:KeyRefreshSeconds", "1");
        builder.UseSetting("RateLimiting:AuthToken:PermitLimit", "1000");
        builder.UseSetting("RateLimiting:AvailabilitySearch:AnonymousPermitLimit", "1000");
        builder.UseSetting("RateLimiting:AvailabilitySearch:UserPermitLimit", "1000");
        builder.UseSetting("RateLimiting:PricingQuote:AnonymousPermitLimit", "1000");
        builder.UseSetting("RateLimiting:PricingQuote:UserPermitLimit", "1000");
        builder.UseSetting("RateLimiting:Global:PermitLimit", "10000");
        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureServices(services => services.AddTransient<IStartupFilter, PeerAddressFilter>());
    }

    public static Dictionary<string, string> Settings(params (string Key, object Value)[] values) =>
        values.ToDictionary(v => v.Key, v => Convert.ToString(v.Value, CultureInfo.InvariantCulture)!);

    private sealed class PeerAddressFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((HttpContext context, RequestDelegate nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(PeerIp);
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
