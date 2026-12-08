namespace Loyalty.Api.Domain;

/// <summary>What one booking event means for loyalty: the booking's points after it, and the stay end they post on.</summary>
/// <param name="EventId">The envelope <c>eventId</c>: the ledger's idempotency key (<c>SourceEventId</c>).</param>
/// <param name="Kind">The ledger kind this event writes (<see cref="LedgerKinds"/>).</param>
/// <param name="BookingId">The booking the event belongs to.</param>
/// <param name="GuestId">The booking's guest: the member the points belong to.</param>
/// <param name="HotelId">The booking's hotel.</param>
/// <param name="CheckOut">The stay end (hotel calendar date) the points post on.</param>
/// <param name="Points">The booking's points after the event: 0 once cancelled.</param>
/// <param name="Cancelled">Whether the booking is cancelled after the event.</param>
/// <param name="StreamVersion">The booking stream version of the event (out-of-order guard).</param>
/// <param name="OccurredAt">When the event occurred (UTC).</param>
public sealed record BookingPointsChange(
    Guid EventId,
    string Kind,
    Guid BookingId,
    Guid GuestId,
    int HotelId,
    DateOnly CheckOut,
    int Points,
    bool Cancelled,
    int StreamVersion,
    DateTimeOffset OccurredAt);

/// <summary>Kinds of <see cref="LedgerEntry"/>.</summary>
public static class LedgerKinds
{
    /// <summary>Points of a new booking (<c>BookingCreated</c>), pending until the stay ends.</summary>
    public const string Earn = "Earn";

    /// <summary>Change of a booking's points by the delta of its new total (<c>BookingDatesChanged</c>).</summary>
    public const string Adjust = "Adjust";

    /// <summary>A cancelled booking's points taken back (<c>BookingCancelled</c>).</summary>
    public const string Reverse = "Reverse";

    /// <summary>An Admin's manual credit or debit, with a reason code.</summary>
    public const string Manual = "Manual";

    public static IReadOnlyList<string> All { get; } = [Earn, Adjust, Reverse, Manual];
}

/// <summary>Reason codes of a manual adjustment: coded values, never free text, so the ledger holds no personal data.</summary>
public static class AdjustmentReasons
{
    public const string Goodwill = "Goodwill";
    public const string Correction = "Correction";

    public static IReadOnlyList<string> All { get; } = [Goodwill, Correction];
}

/// <summary>
/// One movement of points (services.md 6.5 <c>PointsLedger</c>): append-only, the audit trail of every balance. The
/// runtime role may only SELECT and INSERT it. <see cref="SourceEventId"/> is unique, so a redelivered event can never
/// credit twice. Holds ids, amounts, a role and coded reasons only.
/// </summary>
public sealed class LedgerEntry
{
    private LedgerEntry()
    {
        Kind = string.Empty;
    }

    public LedgerEntry(Guid guestId, Guid sourceEventId, string kind, int points, Guid? bookingId, DateTimeOffset occurredAt,
        DateTimeOffset recordedAt, string? reasonCode = null, string? actorRole = null) : this()
    {
        GuestId = guestId;
        SourceEventId = sourceEventId;
        Kind = kind;
        Points = points;
        BookingId = bookingId;
        OccurredAt = occurredAt;
        RecordedAt = recordedAt;
        ReasonCode = reasonCode;
        ActorRole = actorRole;
    }

    public long Id { get; private set; }

    public Guid GuestId { get; private set; }

    /// <summary>The booking event, or a new UUIDv7 for a manual adjustment.</summary>
    public Guid SourceEventId { get; private set; }

    public string Kind { get; private set; }

    /// <summary>Signed: a credit is positive, a reversal or debit negative. Never zero.</summary>
    public int Points { get; private set; }

    public Guid? BookingId { get; private set; }

    /// <summary>When the movement happened (the event's <c>occurredAt</c>).</summary>
    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>When loyalty-api wrote it.</summary>
    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary><see cref="AdjustmentReasons"/>; manual entries only.</summary>
    public string? ReasonCode { get; private set; }

    /// <summary>Role of the Admin who adjusted (as the export reports staff: a role, not an identity).</summary>
    public string? ActorRole { get; private set; }
}

/// <summary>
/// The points one booking holds now (<c>BookingAccruals</c>). Events of one booking arrive on separate queues, so their
/// order is not guaranteed: the highest <see cref="StreamVersion"/> wins and an older event changes nothing. The ledger
/// entry for an event is the difference between the points before and after it.
/// </summary>
public sealed class BookingAccrual
{
    private BookingAccrual()
    {
    }

    public BookingAccrual(Guid bookingId, Guid guestId)
    {
        BookingId = bookingId;
        GuestId = guestId;
    }

    public Guid BookingId { get; private set; }

    public Guid GuestId { get; private set; }

    public int HotelId { get; private set; }

    /// <summary>The stay's last day: the points are pending until then and posted from that day on.</summary>
    public DateOnly CheckOut { get; private set; }

    public int Points { get; private set; }

    public bool Cancelled { get; private set; }

    /// <summary>0 until the first event is applied.</summary>
    public int StreamVersion { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Applies an event; returns the change of points, or null when the event is stale or a duplicate.</summary>
    public int? Apply(BookingPointsChange change, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (change.BookingId != BookingId || change.GuestId != GuestId)
        {
            throw new ArgumentException("The event belongs to another booking or guest.", nameof(change));
        }

        if (change.StreamVersion <= StreamVersion)
        {
            return null;
        }

        // Cancelled is final: a later version of a cancelled booking (none exists today) cannot bring points back.
        var points = Cancelled || change.Cancelled ? 0 : change.Points;
        var delta = points - Points;
        HotelId = change.HotelId;
        CheckOut = change.CheckOut;
        Points = points;
        Cancelled = Cancelled || change.Cancelled;
        StreamVersion = change.StreamVersion;
        UpdatedAt = now;
        return delta;
    }
}
