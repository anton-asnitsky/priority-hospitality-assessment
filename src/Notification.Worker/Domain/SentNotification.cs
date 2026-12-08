namespace Notification.Worker.Domain;

/// <summary>Which e-mail a booking fact triggers (services.md 6.3).</summary>
public enum NotificationKind
{
    Confirmation,
    Change,
    Cancellation,

    /// <summary>F-71: the guest reached a higher loyalty tier (<c>LoyaltyTierChanged</c>, promotions only).</summary>
    TierUpgrade,
}

/// <summary>What happened to a notification.</summary>
public enum NotificationOutcome
{
    /// <summary>Handed to the SMTP server.</summary>
    Sent,

    /// <summary>booking-api no longer knows the guest or erased them (404 / 410, ADR 0015): nothing to send.</summary>
    SkippedGuestNotFound,
}

/// <summary>
/// The send log (services.md 6.3): one row per source event, keyed by <see cref="SourceEventId"/> (unique, doubles as
/// idempotency). Holds ids only, never the e-mail address, name or message text (T-17, data minimisation).
/// </summary>
public sealed class SentNotification
{
    private SentNotification()
    {
    }

    public Guid Id { get; private set; }

    public Guid SourceEventId { get; private set; }

    public string EventType { get; private set; } = string.Empty;

    /// <summary>The booking the e-mail is about; null for a loyalty e-mail (F-71), which is about the member.</summary>
    public Guid? BookingId { get; private set; }

    public Guid GuestId { get; private set; }

    public NotificationKind Kind { get; private set; }

    public NotificationOutcome Outcome { get; private set; }

    /// <summary>Languages of the e-mail, e.g. <c>en,he</c>.</summary>
    public string Languages { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public static SentNotification Create(
        Guid sourceEventId,
        string eventType,
        Guid? bookingId,
        Guid guestId,
        NotificationKind kind,
        NotificationOutcome outcome,
        IEnumerable<string> languages,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentNullException.ThrowIfNull(languages);
        return new SentNotification
        {
            Id = Guid.CreateVersion7(now),
            SourceEventId = sourceEventId,
            EventType = eventType,
            BookingId = bookingId,
            GuestId = guestId,
            Kind = kind,
            Outcome = outcome,
            Languages = string.Join(',', languages),
            CreatedAt = now,
        };
    }
}
