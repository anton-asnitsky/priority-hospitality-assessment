using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

namespace Booking.Api.Edge;

/// <summary>
/// Trusted reverse proxies, section <c>ForwardedHeaders</c> (ADR 0016 section 1, T-06). Only a request whose TCP peer
/// is listed here may set the client address through <c>X-Forwarded-For</c>; by default nobody is trusted.
/// </summary>
public sealed class TrustedProxyOptions
{
    public const string SectionName = "ForwardedHeaders";

    /// <summary>IP addresses of the proxies in front of the API (compose: the frontend nginx).</summary>
    [Required]
    public string[] KnownProxies { get; set; } = [];
}

/// <summary>
/// The client address for rate limits and logs (F-46). The proxy overwrites <c>X-Forwarded-For</c> with the address
/// it saw, and <c>ForwardLimit = 1</c> takes only that last hop, so a client-sent value is never believed. A
/// spoofed header from an untrusted peer is ignored; identity never comes from headers (ADR 0014).
/// </summary>
public static class ForwardedHeadersSetup
{
    public static IServiceCollection AddTrustedProxies(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<TrustedProxyOptions>()
            .Bind(configuration.GetSection(TrustedProxyOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(options => options.KnownProxies.All(ip => IPAddress.TryParse(ip, out _)),
                "ForwardedHeaders:KnownProxies must hold IP addresses only.")
            .ValidateOnStart();
        services.AddOptions<ForwardedHeadersOptions>()
            .Configure<IOptions<TrustedProxyOptions>>((forwarded, trusted) =>
            {
                // With both lists empty the middleware would trust every peer, so no trusted proxy means the
                // header is not processed at all.
                forwarded.ForwardedHeaders = trusted.Value.KnownProxies.Length > 0 ? ForwardedHeaders.XForwardedFor : ForwardedHeaders.None;
                forwarded.ForwardLimit = 1;
                // The defaults trust loopback; replace them with the configured list.
                forwarded.KnownProxies.Clear();
                forwarded.KnownIPNetworks.Clear();
                foreach (var ip in trusted.Value.KnownProxies)
                {
                    forwarded.KnownProxies.Add(IPAddress.Parse(ip));
                }
            });
        return services;
    }
}
