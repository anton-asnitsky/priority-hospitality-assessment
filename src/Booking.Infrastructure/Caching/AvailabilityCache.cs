using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Booking.Application.Rooms;
using Booking.Domain.Bookings;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;

namespace Booking.Infrastructure.Caching;

/// <summary>
/// F-51 (ADR 0013): availability results in HybridCache (L1 memory 10 s, L2 Redis 60 s, +/- 10 % jitter, per-key
/// stampede protection). Keys come only from the validated stay, never from raw input (T-36), and embed the
/// generation token of every month the stay touches; a booking change renews the tokens of its old and new months.
/// </summary>
public sealed partial class AvailabilityCache(
    HybridCache cache,
    IGenerationStore generations,
    RedisCircuit circuit,
    CacheMetrics metrics,
    ILogger<AvailabilityCache> logger) : IAvailabilityCache
{
    /// <summary>Bumped when <see cref="AvailabilityResult"/> changes shape.</summary>
    public const string KeyPrefix = "avail:v1";

    public static readonly TimeSpan DistributedTtl = TimeSpan.FromSeconds(60);

    public static readonly TimeSpan LocalTtl = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The filter segment of the key (16 hex chars of SHA-256 over the filter set). Always the empty set: F-61 filters
    /// narrow the cached unfiltered result in memory, so every filter combination shares the entry of its stay.
    /// </summary>
    public static readonly string NoFilters = Hash(string.Empty);

    public async ValueTask<AvailabilityResult> GetOrCreateAsync(
        int hotelId,
        StayPeriod stay,
        Func<CancellationToken, ValueTask<AvailabilityResult>> factory,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stay);
        ArgumentNullException.ThrowIfNull(factory);
        var tokens = await TryGetTokensAsync(hotelId, stay, cancellationToken);
        if (tokens is null)
        {
            // Without the current tokens no entry can be trusted: straight to the database.
            metrics.Request("bypass");
            return await factory(cancellationToken);
        }

        var missed = false;
        var result = await cache.GetOrCreateAsync(
            EntryKey(hotelId, stay, NoFilters, tokens),
            async token =>
            {
                missed = true;
                return await factory(token);
            },
            EntryOptions(),
            cancellationToken: cancellationToken);
        metrics.Request(missed ? "miss" : "hit");
        return result;
    }

    public async Task InvalidateAsync(int hotelId, IReadOnlyCollection<StayPeriod> stays, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stays);
        var keys = stays.SelectMany(Months).Distinct().Select(month => GenerationKey(hotelId, month)).ToList();
        if (keys.Count == 0)
        {
            return;
        }

        try
        {
            await generations.RenewAsync(keys, cancellationToken);
            circuit.Success();
            metrics.Invalidation("ok");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The booking has committed; the 60 s TTL bounds what a search can miss (ADR 0013).
            circuit.Failure();
            metrics.Error("invalidate");
            metrics.Invalidation("failed");
            LogInvalidationFailed(logger, hotelId, keys.Count, ex.GetType().Name);
        }
    }

    /// <summary>Every month with at least one night of <c>[CheckIn, CheckOut)</c>.</summary>
    public static IEnumerable<DateOnly> Months(StayPeriod stay)
    {
        ArgumentNullException.ThrowIfNull(stay);
        var month = new DateOnly(stay.CheckIn.Year, stay.CheckIn.Month, 1);
        var lastNight = stay.CheckOut.AddDays(-1);
        for (; month <= lastNight; month = month.AddMonths(1))
        {
            yield return month;
        }
    }

    public static string GenerationKey(int hotelId, DateOnly month) =>
        string.Create(CultureInfo.InvariantCulture, $"{KeyPrefix}:h{hotelId}:gen:m{month:yyyy-MM}");

    public static string EntryKey(int hotelId, StayPeriod stay, string filterHash, IReadOnlyList<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(stay);
        ArgumentNullException.ThrowIfNull(tokens);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{KeyPrefix}:h{hotelId}:{stay.CheckIn:yyyyMMdd}:{stay.CheckOut:yyyyMMdd}:{filterHash}:g{Hash(string.Join(',', tokens))}");
    }

    private async Task<string[]?> TryGetTokensAsync(int hotelId, StayPeriod stay, CancellationToken cancellationToken)
    {
        if (!circuit.TryEnter())
        {
            return null;
        }

        try
        {
            var tokens = await generations.GetAsync(Months(stay).Select(month => GenerationKey(hotelId, month)).ToList(), cancellationToken);
            circuit.Success();
            return tokens;
        }
        catch (OperationCanceledException)
        {
            circuit.Abandon();
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (circuit.Failure())
            {
                LogCircuitOpened(logger, RedisCircuit.OpenFor.TotalSeconds, ex.GetType().Name);
            }

            metrics.Error("generation");
            return null;
        }
    }

    private static HybridCacheEntryOptions EntryOptions()
    {
        // +/- 10 % so entries written together do not expire together.
        var jitter = 0.9 + (Random.Shared.NextDouble() * 0.2);
        return new HybridCacheEntryOptions { Expiration = DistributedTtl * jitter, LocalCacheExpiration = LocalTtl * jitter };
    }

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..16];

    [LoggerMessage(EventId = 5101, Level = LogLevel.Warning, Message = "Availability cache invalidation failed for hotel {HotelId} ({MonthCount} months): {ErrorType}; entries expire within the TTL")]
    private static partial void LogInvalidationFailed(ILogger logger, int hotelId, int monthCount, string errorType);

    [LoggerMessage(EventId = 5102, Level = LogLevel.Warning, Message = "Redis unavailable ({ErrorType}): availability searches bypass the cache for {Seconds} s")]
    private static partial void LogCircuitOpened(ILogger logger, double seconds, string errorType);
}
