namespace Notification.Worker.Application;

/// <summary>
/// F-62 use case (ADR 0015 step 4): <c>GuestErased</c> -> delete the send log rows of the guest. They hold ids only,
/// but the erasure removes the link between the guest and the e-mails sent to them. Exactly once through the inbox, in
/// the same transaction. E-mails already delivered (and Mailpit's copies) are outside the service (RR-11).
/// </summary>
public sealed partial class PurgeErasedGuest(INotificationStore store, ILogger<PurgeErasedGuest> logger)
{
    public async Task HandleAsync(GuestErasure erasure, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(erasure);
        await using var inbox = await store.BeginAsync(erasure.EventId, cancellationToken);
        if (inbox.IsDuplicate)
        {
            LogDuplicate(logger, erasure.EventId);
            return;
        }

        var deleted = await inbox.CompletePurgeAsync(erasure.GuestId, cancellationToken);
        LogPurged(logger, erasure.GuestId, deleted);
    }

    [LoggerMessage(EventId = 5314, Level = LogLevel.Information, Message = "Guest {GuestId} erased: {Deleted} send log rows deleted")]
    private static partial void LogPurged(ILogger logger, Guid guestId, int deleted);

    [LoggerMessage(EventId = 5315, Level = LogLevel.Information, Message = "GuestErased {EventId} was already handled; skipped")]
    private static partial void LogDuplicate(ILogger logger, Guid eventId);
}
