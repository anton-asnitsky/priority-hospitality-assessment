using Notification.Worker.Domain;

namespace Notification.Worker.Application;

/// <summary>The minimum an e-mail needs (T-51); held in memory for one send only, never stored or logged.</summary>
public sealed record GuestContact(string Email, string FirstName);

/// <summary>booking-api <c>GET /internal/guests/{id}/contact</c>; <see langword="null"/> when the guest no longer exists.</summary>
public interface IGuestContactClient
{
    Task<GuestContact?> FindAsync(Guid guestId, CancellationToken cancellationToken);
}

/// <summary>A rendered e-mail: plain text and HTML alternatives.</summary>
public sealed record EmailMessage(string To, string ToName, string Subject, string TextBody, string HtmlBody);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// Inbox + send log in one database transaction (ADR 0006 "Consumer"): <see cref="BeginAsync"/> claims the event id
/// (a duplicate delivery finds it taken and does nothing); <see cref="IInboxTransaction.CompleteAsync"/> writes the
/// log row and commits both. Disposing without completing rolls the claim back, so the message is retried.
/// </summary>
public interface INotificationStore
{
    Task<IInboxTransaction> BeginAsync(Guid eventId, CancellationToken cancellationToken);
}

public interface IInboxTransaction : IAsyncDisposable
{
    /// <summary>The event was already processed by this consumer: ack and do nothing.</summary>
    bool IsDuplicate { get; }

    Task CompleteAsync(SentNotification notification, CancellationToken cancellationToken);

    /// <summary>F-62: deletes the guest's send log rows and commits with the inbox row; returns how many went.</summary>
    Task<int> CompletePurgeAsync(Guid guestId, CancellationToken cancellationToken);
}
