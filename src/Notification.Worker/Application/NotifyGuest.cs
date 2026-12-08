using Microsoft.Extensions.Options;
using Notification.Worker.Domain;

namespace Notification.Worker.Application;

/// <summary><c>Notification:*</c> settings.</summary>
public sealed class NotificationOptions
{
    public const string SectionName = "Notification";

    /// <summary>Languages of every e-mail, in order (B-07: English and Hebrew).</summary>
    public IList<string> Languages { get; } = [];

    /// <summary>Used when <see cref="Languages"/> is not configured.</summary>
    public static readonly IReadOnlyList<string> DefaultLanguages = [EmailComposer.English, EmailComposer.Hebrew];

    public IReadOnlyList<string> EffectiveLanguages => Languages.Count == 0 ? DefaultLanguages : [.. Languages];
}

/// <summary>
/// F-52 use case: one booking event -> at most one e-mail (services.md 6.3). Claims the event id in the inbox first,
/// so a redelivered or duplicated message sends nothing; reads the contact from booking-api only now (it is never
/// stored); a guest booking-api no longer knows is logged as skipped. The log row and the inbox row commit together
/// after the SMTP server accepted the message. A crash between the two can repeat one e-mail on redelivery
/// (at-least-once delivery; the log never holds two rows for one event).
/// </summary>
public sealed partial class NotifyGuest(
    INotificationStore store,
    IGuestContactClient contacts,
    IEmailSender email,
    IOptions<NotificationOptions> options,
    TimeProvider time,
    ILogger<NotifyGuest> logger)
{
    public async Task HandleAsync(BookingMail mail, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mail);
        await using var inbox = await store.BeginAsync(mail.EventId, cancellationToken);
        if (inbox.IsDuplicate)
        {
            LogDuplicate(logger, mail.EventType, mail.EventId);
            return;
        }

        var languages = options.Value.EffectiveLanguages;
        var contact = await contacts.FindAsync(mail.GuestId, cancellationToken);
        NotificationOutcome outcome;
        if (contact is null)
        {
            outcome = NotificationOutcome.SkippedGuestNotFound;
        }
        else
        {
            await email.SendAsync(EmailComposer.Compose(mail, contact, languages), cancellationToken);
            outcome = NotificationOutcome.Sent;
        }

        await inbox.CompleteAsync(
            SentNotification.Create(mail.EventId, mail.EventType, mail.BookingId, mail.GuestId, mail.Kind, outcome, languages, time.GetUtcNow()),
            cancellationToken);
        // Ids only: never the address, name or text (T-17).
        LogHandled(logger, mail.Kind, mail.BookingId, outcome);
    }

    /// <summary>F-71: the tier upgrade e-mail, with the same inbox, contact lookup and send log as a booking e-mail.</summary>
    public async Task HandleAsync(TierUpgradeMail mail, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mail);
        await using var inbox = await store.BeginAsync(mail.EventId, cancellationToken);
        if (inbox.IsDuplicate)
        {
            LogDuplicate(logger, mail.EventType, mail.EventId);
            return;
        }

        var languages = options.Value.EffectiveLanguages;
        var contact = await contacts.FindAsync(mail.GuestId, cancellationToken);
        NotificationOutcome outcome;
        if (contact is null)
        {
            outcome = NotificationOutcome.SkippedGuestNotFound;
        }
        else
        {
            await email.SendAsync(EmailComposer.Compose(mail, contact, languages), cancellationToken);
            outcome = NotificationOutcome.Sent;
        }

        await inbox.CompleteAsync(
            SentNotification.Create(mail.EventId, mail.EventType, bookingId: null, mail.GuestId, NotificationKind.TierUpgrade, outcome, languages,
                time.GetUtcNow()),
            cancellationToken);
        LogTierHandled(logger, mail.Tier, mail.GuestId, outcome);
    }

    [LoggerMessage(EventId = 5314, Level = LogLevel.Information, Message = "Tier upgrade ({Tier}) e-mail for guest {GuestId}: {Outcome}")]
    private static partial void LogTierHandled(ILogger logger, string tier, Guid guestId, NotificationOutcome outcome);

    [LoggerMessage(EventId = 5311, Level = LogLevel.Information, Message = "{Kind} e-mail for booking {BookingId}: {Outcome}")]
    private static partial void LogHandled(ILogger logger, NotificationKind kind, Guid bookingId, NotificationOutcome outcome);

    [LoggerMessage(EventId = 5312, Level = LogLevel.Information, Message = "{EventType} {EventId} was already handled; skipped")]
    private static partial void LogDuplicate(ILogger logger, string eventType, Guid eventId);
}
