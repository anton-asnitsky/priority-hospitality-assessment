using StackExchange.Redis;

namespace Booking.Infrastructure.Caching;

/// <summary>
/// One multiplexer for the generation tokens and the L2 entries. Deployment view 5.2 timeouts (connect 500 ms,
/// operations 250 ms) apply unless the connection string sets its own; it never fails start-up (P5).
/// </summary>
public sealed class RedisConnection : IAsyncDisposable
{
    private readonly ConfigurationOptions _options;
    private readonly Lazy<Task<IConnectionMultiplexer>> _connection;

    public RedisConnection(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _options = Options(connectionString);
        _connection = new Lazy<Task<IConnectionMultiplexer>>(async () => await ConnectionMultiplexer.ConnectAsync(_options));
    }

    public Task<IConnectionMultiplexer> GetAsync() => _connection.Value;

    public static ConfigurationOptions Options(string connectionString)
    {
        var options = ConfigurationOptions.Parse(connectionString);
        var given = connectionString.ToUpperInvariant();
        if (!given.Contains("CONNECTTIMEOUT", StringComparison.Ordinal))
        {
            options.ConnectTimeout = 500;
        }

        if (!given.Contains("SYNCTIMEOUT", StringComparison.Ordinal))
        {
            options.SyncTimeout = 250;
        }

        if (!given.Contains("ASYNCTIMEOUT", StringComparison.Ordinal))
        {
            options.AsyncTimeout = 250;
        }

        options.AbortOnConnectFail = false;
        options.ClientName = "booking-api";
        // Least privilege (T-36): the ACL user may run data commands only, so the client must not need admin ones.
        // No tie-breaker key, no configuration channel (SUBSCRIBE), no CONFIG / CLUSTER probing of a standalone server.
        options.TieBreaker = string.Empty;
        options.ConfigurationChannel = string.Empty;
        options.CommandMap = CommandMap.Create(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CONFIG", "CLUSTER" }, available: false);
        return options;
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection.IsValueCreated)
        {
            var connection = await _connection.Value;
            await connection.DisposeAsync();
        }
    }
}
