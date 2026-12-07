using System.Collections.Concurrent;
using System.Security.Cryptography;
using StackExchange.Redis;

namespace Booking.Infrastructure.Caching;

/// <summary>
/// One opaque generation token per hotel-month. Cache keys embed the tokens of the months a stay touches, so
/// replacing a token after a booking change makes every older entry for that month unreachable on every instance
/// (ADR 0013 fallback design: HybridCache tag invalidation is not seen by other instances).
/// </summary>
public interface IGenerationStore
{
    Task<string[]> GetAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken);

    Task RenewAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken);
}

internal static class GenerationToken
{
    /// <summary>Random, never a counter: a token lost to eviction or a restart can never match an old entry again.</summary>
    public static string New() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
}

/// <summary>Core mode (no Redis): one instance, so in-process tokens are exact.</summary>
public sealed class InMemoryGenerationStore : IGenerationStore
{
    private readonly ConcurrentDictionary<string, string> _tokens = new(StringComparer.Ordinal);

    public Task<string[]> GetAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        return Task.FromResult(keys.Select(key => _tokens.GetOrAdd(key, _ => GenerationToken.New())).ToArray());
    }

    public Task RenewAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        foreach (var key in keys)
        {
            _tokens[key] = GenerationToken.New();
        }

        return Task.CompletedTask;
    }
}

/// <summary>Shared tokens in Redis, so every booking-api instance sees a renewal on its next search.</summary>
public sealed class RedisGenerationStore(RedisConnection connection) : IGenerationStore
{
    public async Task<string[]> GetAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var database = (await connection.GetAsync()).GetDatabase();
        var redisKeys = keys.Select(key => (RedisKey)key).ToArray();
        var values = await database.StringGetAsync(redisKeys);
        var tokens = new string[keys.Count];
        for (var i = 0; i < keys.Count; i++)
        {
            if (values[i].HasValue)
            {
                tokens[i] = values[i].ToString();
                continue;
            }

            // First search of the month (or the token was evicted): the first writer wins, everyone reads its token.
            await database.StringSetAsync(redisKeys[i], GenerationToken.New(), when: When.NotExists);
            tokens[i] = (await database.StringGetAsync(redisKeys[i])).ToString();
        }

        return tokens;
    }

    public async Task RenewAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var database = (await connection.GetAsync()).GetDatabase();
        await Task.WhenAll(keys.Select(key => database.StringSetAsync(key, GenerationToken.New())));
    }
}
