using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Booking.Infrastructure.Idempotency;

/// <summary>Deletes expired idempotency keys every hour, 5,000 per statement (D-08, 24 h retention).</summary>
public sealed partial class IdempotencyKeyCleanup(IServiceScopeFactory scopes, TimeProvider time, ILogger<IdempotencyKeyCleanup> logger) : BackgroundService
{
    private const int Chunk = 5000;

    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // A random first delay, so replicas started together do not clean up together.
#pragma warning disable CA5394 // Spread, not security.
        var delay = TimeSpan.FromSeconds(Random.Shared.Next(30, 300));
#pragma warning restore CA5394
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, time, stoppingToken);
                var deleted = await CleanUpAsync(stoppingToken);
                if (deleted > 0)
                {
                    LogDeleted(logger, deleted);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogFailed(logger, exception);
            }

            delay = Interval;
        }
    }

    public async Task<int> CleanUpAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var now = time.GetUtcNow();
        var deleted = 0;
        int chunk;
        do
        {
            var expired = db.IdempotencyKeys.Where(k => k.ExpiresAt <= now).OrderBy(k => k.ExpiresAt).Take(Chunk).Select(k => new { k.UserId, k.Key });
            chunk = await db.IdempotencyKeys
                .Where(k => expired.Any(e => e.UserId == k.UserId && e.Key == k.Key))
                .ExecuteDeleteAsync(cancellationToken);
            deleted += chunk;
        }
        while (chunk == Chunk);
        return deleted;
    }

    [LoggerMessage(EventId = 5211, Level = LogLevel.Information, Message = "Deleted {Count} expired idempotency keys")]
    private static partial void LogDeleted(ILogger logger, int count);

    [LoggerMessage(EventId = 5212, Level = LogLevel.Warning, Message = "Idempotency key clean-up failed; retrying in an hour")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
