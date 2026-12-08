using System.Threading.RateLimiting;
using Booking.Api.Auth;
using Booking.Application.Abstractions;
using Booking.Application.Security;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.Extensions.Options;

namespace Booking.Api.Realtime;

/// <summary><c>Realtime:*</c> limits of the hub (ADR 0016 <c>hub-connections</c>, threat T-26).</summary>
public sealed class RealtimeOptions
{
    public const string SectionName = "Realtime";

    /// <summary>Open connections per user; the SPA needs one per tab.</summary>
    [System.ComponentModel.DataAnnotations.Range(1, 100)]
    public int MaxConnectionsPerUser { get; set; } = 5;
}

/// <summary>F-66 wiring of the SignalR hub (frontend.md section 6, ADR 0014 section 5, ADR 0016).</summary>
public static class RealtimeSetup
{
    public const string ConnectionsRateLimitPolicy = "hub-connections";

    public static IServiceCollection AddRealtime(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<RealtimeOptions>()
            .Bind(configuration.GetSection(RealtimeOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSignalR(hub =>
        {
            // Clients send nothing but pings and the handshake (T-26).
            hub.MaximumReceiveMessageSize = 32 * 1024;
            hub.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
            hub.KeepAliveInterval = TimeSpan.FromSeconds(15);
            hub.EnableDetailedErrors = false;
        });
        services.AddSingleton<IBookingChangeNotifier, SignalRBookingChangeNotifier>();
        services.AddRateLimiter(limiter => limiter.AddPolicy(ConnectionsRateLimitPolicy, context =>
        {
            // A concurrency lease lives as long as the request, and a WebSocket request as long as the connection.
            var limit = context.RequestServices.GetRequiredService<IOptions<RealtimeOptions>>().Value.MaxConnectionsPerUser;
            var key = context.RequestServices.GetRequiredService<ICurrentUser>().UserId is { } id ? $"user:{id}" : "anonymous";
            context.Items[AuthSetup.PartitionItem] = key;
            return RateLimitPartition.GetConcurrencyLimiter(key, _ => new ConcurrencyLimiterOptions { PermitLimit = limit, QueueLimit = 0 });
        }));
        return services;
    }

    public static IEndpointConventionBuilder MapRealtime(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapHub<BookingsHub>(BookingsHub.Path, options =>
            {
                // WebSockets only: one long request per connection, which the per-user concurrency limit counts (T-26).
                options.Transports = HttpTransportType.WebSockets;
                // The connection ends when its token expires; the client reconnects with a fresh one (T-26).
                options.CloseOnAuthenticationExpiration = true;
                options.ApplicationMaxBufferSize = 32 * 1024;
                options.TransportMaxBufferSize = 32 * 1024;
            })
            .RequireRateLimiting(ConnectionsRateLimitPolicy);
}
