using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Booking.Infrastructure.Caching;

/// <summary>Readiness reports Degraded, never Unhealthy, while Redis is down: search still works from the database (ADR 0013).</summary>
public sealed class RedisCacheHealthCheck(RedisConnection connection, RedisCircuit circuit) : IHealthCheck
{
    public const string Name = "redis";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (circuit.IsOpen)
        {
            return HealthCheckResult.Degraded("Redis circuit open; availability is served from the database.");
        }

        try
        {
            var multiplexer = await connection.GetAsync();
            await multiplexer.GetDatabase().PingAsync();
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The type only: a Redis error message can carry the endpoint.
            return HealthCheckResult.Degraded($"Redis unreachable ({ex.GetType().Name}); availability is served from the database.");
        }
    }
}
