using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Notification.Worker.Application;
using Notification.Worker.Domain;
using Npgsql;

namespace Notification.Worker.Infrastructure.Persistence;

/// <summary>
/// <see cref="INotificationStore"/> on PostgreSQL. <see cref="BeginAsync"/> opens a transaction and inserts the inbox
/// row at once: its primary key lock makes a concurrent duplicate wait, then fail with a unique violation, which is
/// reported as <see cref="IInboxTransaction.IsDuplicate"/>.
/// </summary>
internal sealed class NotificationStore(NotificationDbContext db, TimeProvider time) : INotificationStore
{
    public async Task<IInboxTransaction> BeginAsync(Guid eventId, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.ProcessedMessages.Add(new ProcessedMessage { EventId = eventId, Consumer = NotificationDbContext.ConsumerName, ProcessedAt = time.GetUtcNow() });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return new InboxTransaction(db, transaction, isDuplicate: false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return new InboxTransaction(db, transaction, isDuplicate: true);
        }
    }

    private sealed class InboxTransaction(NotificationDbContext db, IDbContextTransaction transaction, bool isDuplicate) : IInboxTransaction
    {
        private bool _completed;

        public bool IsDuplicate { get; } = isDuplicate;

        public async Task CompleteAsync(SentNotification notification, CancellationToken cancellationToken)
        {
            if (IsDuplicate || _completed)
            {
                throw new InvalidOperationException("The inbox transaction is a duplicate or already completed.");
            }

            db.Notifications.Add(notification);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            _completed = true;
        }

        public async Task<int> CompletePurgeAsync(Guid guestId, CancellationToken cancellationToken)
        {
            if (IsDuplicate || _completed)
            {
                throw new InvalidOperationException("The inbox transaction is a duplicate or already completed.");
            }

            var deleted = await db.Notifications.Where(n => n.GuestId == guestId).ExecuteDeleteAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            _completed = true;
            return deleted;
        }

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}

/// <summary>Deletes inbox rows older than the longest redelivery window (ADR 0006: 30 days), hourly.</summary>
internal sealed partial class InboxCleanup(IServiceScopeFactory scopes, TimeProvider time, ILogger<InboxCleanup> logger) : BackgroundService
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), time);
        do
        {
            try
            {
                await PurgeAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                LogFailed(logger, ex.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task<int> PurgeAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        var cutoff = time.GetUtcNow() - Retention;
        return await db.ProcessedMessages.Where(m => m.ProcessedAt < cutoff).ExecuteDeleteAsync(cancellationToken);
    }

    [LoggerMessage(EventId = 5313, Level = LogLevel.Warning, Message = "Inbox clean-up failed ({Error}); retrying in an hour")]
    private static partial void LogFailed(ILogger logger, string error);
}
