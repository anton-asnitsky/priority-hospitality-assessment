using System.Text.Json;
using Booking.Contracts;
using Booking.Infrastructure.Persistence;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client.Exceptions;

namespace Booking.Infrastructure.Messaging;

/// <summary><c>Outbox:*</c> settings of the relay (ADR 0006).</summary>
public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    public int BatchSize { get; set; } = 50;

    /// <summary>Idle wait between polls when the last batch was not full.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>How long a claimed row stays invisible to other relays; a crashed relay's rows come back after it.</summary>
    public TimeSpan Lease { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Longest wait for one publisher confirm.</summary>
    public TimeSpan PublishTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public TimeSpan RetryBase { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan RetryCap { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Published rows are kept this long for diagnostics, then deleted.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(7);

    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromHours(1);
}

/// <summary>What the readiness check reports: the outcome of the relay's last publish.</summary>
public sealed class OutboxRelayStatus
{
    private volatile string? _lastError;

    public string? LastError => _lastError;

    internal void Succeeded() => _lastError = null;

    internal void Failed(string error) => _lastError = error;
}

/// <summary>
/// F-52 (ADR 0006): relays committed outbox rows to the <c>booking.events</c> exchange, at least once.
/// <c>outbox_claim</c> leases a batch with <c>FOR UPDATE SKIP LOCKED</c>, so several API replicas never send the same
/// row at the same time; each message is published with confirms and <c>mandatory</c>, then marked published. A failure
/// pushes the row back with exponential backoff (1 s, 2 s, 4 s ... capped at 30 s); nothing is ever dropped, and
/// consumers de-duplicate by <c>eventId</c> (inbox). Order is per stream at best: consumers use <c>streamVersion</c>.
/// </summary>
public sealed partial class OutboxRelay(
    IServiceScopeFactory scopes,
    RabbitMqPublisher publisher,
    OutboxRelayStatus status,
    IOptions<OutboxOptions> options,
    TimeProvider time,
    ILogger<OutboxRelay> logger) : BackgroundService
{
    private const int CleanupChunk = 5000;

    private DateTimeOffset _nextCleanup = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        while (!stoppingToken.IsCancellationRequested)
        {
            var full = false;
            try
            {
                full = await RelayBatchAsync(stoppingToken) >= settings.BatchSize;
                await CleanupIfDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // The database is down or the schema is not migrated yet: try again on the next poll.
                LogRelayFailed(logger, exception);
            }

            if (!full)
            {
                try
                {
                    await Task.Delay(settings.PollInterval, time, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>Claims and publishes one batch; returns how many rows were claimed.</summary>
    public async Task<int> RelayBatchAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var leaseSeconds = (int)Math.Ceiling(settings.Lease.TotalSeconds);
        var batch = await db.OutboxMessages
            .FromSql($"SELECT * FROM public.outbox_claim({settings.BatchSize}, {leaseSeconds})")
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var ordered = batch.OrderBy(message => message.Id).ToList();
        // Stop well before the lease ends: after it another relay may own the rest of the batch.
        var leaseEnds = time.GetUtcNow() + settings.Lease - settings.PublishTimeout;
        for (var i = 0; i < ordered.Count; i++)
        {
            var message = ordered[i];
            if (time.GetUtcNow() >= leaseEnds)
            {
                // The unsent rows keep their lease and are claimed again when it ends.
                break;
            }

            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(settings.PublishTimeout);
                await publisher.PublishAsync(BookingEvents.Exchange, ToOutgoing(message), timeout.Token);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                var retryAt = time.GetUtcNow() + Backoff(message.AttemptCount, settings);
                var error = Describe(exception);
                await Owned(db, message)
                    .ExecuteUpdateAsync(set => set.SetProperty(row => row.NextAttemptAt, retryAt).SetProperty(row => row.LastError, error), CancellationToken.None);
                status.Failed(error);
                LogPublishFailed(logger, message.EventId, message.EventType, message.AttemptCount, retryAt, exception);
                if (exception is PublishException)
                {
                    // Nacked or unroutable: this message only; the broker is up, go on with the batch.
                    continue;
                }

                // The broker is unreachable: give the rest of the batch the same backoff instead of the full lease.
                foreach (var unsent in ordered.Skip(i + 1))
                {
                    await Owned(db, unsent)
                        .ExecuteUpdateAsync(set => set.SetProperty(row => row.NextAttemptAt, retryAt), CancellationToken.None);
                }

                break;
            }

            // Confirmed by the broker. Not cancellable: a second publish would only be de-duplicated, but avoid it.
            var publishedAt = time.GetUtcNow();
            await Owned(db, message)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.PublishedAt, publishedAt).SetProperty(row => row.LastError, (string?)null), CancellationToken.None);
            status.Succeeded();
        }

        return ordered.Count;
    }

    /// <summary>
    /// The row as this relay claimed it. <see cref="OutboxMessage.AttemptCount"/> is the lease token: a row another relay
    /// re-claimed after our lease ended has a higher count, so our late update changes nothing (DBA review F-52).
    /// </summary>
    private static IQueryable<OutboxMessage> Owned(BookingDbContext db, OutboxMessage message) =>
        db.OutboxMessages.Where(row => row.Id == message.Id && row.AttemptCount == message.AttemptCount && row.PublishedAt == null);

    /// <summary>1 s, 2 s, 4 s, ... capped (ADR 0006), with up to 20 % jitter so replicas do not retry in step.</summary>
    public static TimeSpan Backoff(int attempt, OutboxOptions settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var exponent = Math.Clamp(attempt - 1, 0, 30);
        var delay = settings.RetryBase.TotalMilliseconds * Math.Pow(2, exponent);
        var capped = Math.Min(delay, settings.RetryCap.TotalMilliseconds);
#pragma warning disable CA5394 // Jitter, not security.
        var jitter = 1 + (Random.Shared.NextDouble() * 0.2);
#pragma warning restore CA5394
        return TimeSpan.FromMilliseconds(Math.Min(capped * jitter, settings.RetryCap.TotalMilliseconds));
    }

    internal static OutgoingMessage ToOutgoing(OutboxMessage message)
    {
        var headers = JsonSerializer.Deserialize<Dictionary<string, string>>(message.Headers, OutboxWriter.Json)
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
        headers.Remove(MessageHeaders.CorrelationId, out var correlationId);
        using var payload = JsonDocument.Parse(message.Payload);
        var version = payload.RootElement.GetProperty("version").GetInt32();
        return new OutgoingMessage(
            message.EventId,
            message.EventType,
            version,
            message.RoutingKey,
            message.Payload,
            correlationId ?? payload.RootElement.GetProperty("correlationId").GetString()!,
            headers);
    }

    private async Task CleanupIfDueAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = time.GetUtcNow();
        if (now < _nextCleanup)
        {
            return;
        }

        _nextCleanup = now + settings.CleanupInterval;
        var cutoff = now - settings.Retention;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        // In chunks: after a long pause a week of rows must not go in one transaction.
        var deleted = 0;
        int chunk;
        do
        {
            var ids = db.OutboxMessages
                .Where(row => row.PublishedAt != null && row.PublishedAt < cutoff)
                .OrderBy(row => row.Id)
                .Select(row => row.Id)
                .Take(CleanupChunk);
            chunk = await db.OutboxMessages.Where(row => ids.Contains(row.Id)).ExecuteDeleteAsync(cancellationToken);
            deleted += chunk;
        }
        while (chunk == CleanupChunk);
        if (deleted > 0)
        {
            LogCleanedUp(logger, deleted);
        }
    }

    /// <summary>Type and message only: RabbitMQ.Client messages carry no payload data.</summary>
    private static string Describe(Exception exception)
    {
        var text = $"{exception.GetType().Name}: {exception.Message}";
        return text.Length <= 512 ? text : text[..512];
    }

    [LoggerMessage(EventId = 5201, Level = LogLevel.Warning, Message = "Outbox relay pass failed; retrying on the next poll")]
    private static partial void LogRelayFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 5202, Level = LogLevel.Warning, Message = "Publishing {EventId} ({EventType}) failed on attempt {Attempt}; next attempt at {RetryAt}")]
    private static partial void LogPublishFailed(ILogger logger, Guid eventId, string eventType, int attempt, DateTimeOffset retryAt, Exception exception);

    [LoggerMessage(EventId = 5203, Level = LogLevel.Information, Message = "Deleted {Count} published outbox rows past retention")]
    private static partial void LogCleanedUp(ILogger logger, int count);
}
