using Booking.Application.Rooms;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Booking.Infrastructure.Caching;

/// <summary>ADR 0013 wiring. Redis is used only when <c>ConnectionStrings:Redis</c> is set (P3); otherwise L1 only.</summary>
public static class CachingSetup
{
    public const string RedisConnectionName = "Redis";

    public static bool UsesRedis(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration.GetConnectionString(RedisConnectionName));

    public static IServiceCollection AddAvailabilityCache(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton(TimeProvider.System);
        // The web host provides IMeterFactory; tools and tests without one get a plain meter.
        services.AddSingleton(provider => new CacheMetrics(provider.GetService<System.Diagnostics.Metrics.IMeterFactory>()));
        services.AddSingleton<RedisCircuit>();
        services.AddHybridCache(options =>
        {
            // One availability result is a few KB; anything far larger is a bug, not a cache entry.
            options.MaximumPayloadBytes = 256 * 1024;
            options.MaximumKeyLength = 256;
        });

        if (UsesRedis(configuration))
        {
            var connectionString = configuration.GetConnectionString(RedisConnectionName)!;
            services.AddSingleton(_ => new RedisConnection(connectionString));
            services.AddSingleton<IGenerationStore, RedisGenerationStore>();
            services.AddSingleton<IDistributedCache>(provider =>
            {
                var connection = provider.GetRequiredService<RedisConnection>();
                var redis = new RedisCache(Options.Create(new RedisCacheOptions { ConnectionMultiplexerFactory = connection.GetAsync }));
                return new ResilientDistributedCache(redis, provider.GetRequiredService<RedisCircuit>(), provider.GetRequiredService<CacheMetrics>());
            });
        }
        else
        {
            services.AddSingleton<IGenerationStore, InMemoryGenerationStore>();
        }

        services.AddSingleton<IAvailabilityCache, AvailabilityCache>();
        return services;
    }
}
