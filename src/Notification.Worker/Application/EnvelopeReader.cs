using System.Text.Json;
using Booking.Contracts;
using Notification.Worker.Domain;

namespace Notification.Worker.Application;

/// <summary>
/// Reads the envelope v1 and the booking payloads this worker handles (<c>docs/architecture/events</c>). Anything
/// malformed, of another producer or version, or of an unknown type is permanent (<c>schema_invalid</c>,
/// <c>unknown_event_type</c>): it goes to the dead-letter queue without retries.
/// </summary>
public static class EnvelopeReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true };

    /// <summary>A booking e-mail; any other event type is <c>unknown_event_type</c>.</summary>
    public static BookingMail Read(ReadOnlyMemory<byte> body) =>
        ReadEvent(body) as BookingMail
            ?? throw new UnprocessableEventException("unknown_event_type", "This consumer does not handle the event type.");

    /// <summary>The tiers in rank order (<c>loyalty-tier-changed.v1</c>); anything else counts as no tier.</summary>
    private static readonly string[] TierRanks = ["Silver", "Gold", "Platinum"];

    /// <summary>A booking e-mail or, from F-62, a guest erasure, or from F-71 a loyalty tier change.</summary>
    public static WorkerEvent ReadEvent(ReadOnlyMemory<byte> body)
    {
        EventEnvelope envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<EventEnvelope>(body.Span, Json)
                ?? throw new JsonException("Empty envelope.");
        }
        catch (JsonException ex)
        {
            throw new UnprocessableEventException("schema_invalid", "The envelope is not valid JSON of envelope v1.", ex);
        }

        if (envelope.EventId != Guid.Empty && envelope.Producer == LoyaltyEvents.Producer && envelope.Version == 1
            && envelope.EventType == LoyaltyEvents.TierChanged)
        {
            try
            {
                return FromTierChanged(envelope, Data<LoyaltyTierChangedV1>(envelope));
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                throw new UnprocessableEventException("schema_invalid", "The event data does not match its schema.", ex);
            }
        }

        if (envelope.EventId == Guid.Empty || envelope.Producer != BookingEvents.Producer || envelope.Version != 1)
        {
            throw new UnprocessableEventException("schema_invalid", "The envelope is not a booking event of version 1.");
        }

        try
        {
            return envelope.EventType switch
            {
                BookingEvents.GuestErased => FromGuestErased(envelope, Data<GuestErasedV1>(envelope)),
                BookingEvents.Created => FromCreated(envelope, Data<BookingCreatedV1>(envelope)),
                BookingEvents.DatesChanged => FromDatesChanged(envelope, Data<BookingDatesChangedV1>(envelope)),
                BookingEvents.Cancelled => FromCancelled(envelope, Data<BookingCancelledV1>(envelope)),
                _ => throw new UnprocessableEventException("unknown_event_type", "This consumer does not handle the event type."),
            };
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new UnprocessableEventException("schema_invalid", "The event data does not match its schema.", ex);
        }
    }

    // Optional members (e.g. createdByRole, omitted when null) may be missing; required ones are checked below, as a
    // missing JSON property leaves its constructor parameter at its default.
    private static T Data<T>(EventEnvelope envelope) =>
        envelope.Data.ValueKind == JsonValueKind.Object
            ? envelope.Data.Deserialize<T>(Json) ?? throw new JsonException("Empty event data.")
            : throw new JsonException("Event data is not an object.");

    private static GuestErasure FromGuestErased(EventEnvelope envelope, GuestErasedV1 data) =>
        envelope.StreamId == $"guest-{data.GuestId}"
            ? new(envelope.EventId, envelope.EventType, Required(data.GuestId))
            : throw new ArgumentException("The stream is not the erased guest's.", nameof(envelope));

    /// <summary>A promotion to a known tier is an e-mail; a demotion, the same tier or an unknown one is ignored.</summary>
    private static WorkerEvent FromTierChanged(EventEnvelope envelope, LoyaltyTierChangedV1 data)
    {
        var guestId = Required(data.GuestId);
        if (envelope.StreamId != LoyaltyEvents.StreamId(guestId) || data.PointsBalance < 0)
        {
            throw new ArgumentException("The stream is not the member's, or the balance is negative.", nameof(envelope));
        }

        var rank = Rank(data.Tier);
        return rank > 0 && rank > Rank(data.PreviousTier)
            ? new TierUpgradeMail(envelope.EventId, envelope.EventType, guestId, data.PreviousTier, data.Tier!, data.PointsBalance)
            : new IgnoredEvent(envelope.EventId, envelope.EventType);
    }

    private static int Rank(string? tier) => tier is null ? 0 : Array.IndexOf(TierRanks, tier) + 1;

    private static BookingMail FromCreated(EventEnvelope envelope, BookingCreatedV1 data) => new(
        envelope.EventId,
        envelope.EventType,
        NotificationKind.Confirmation,
        Required(data.BookingId),
        Required(data.GuestId),
        Stay(data.RoomNumber, data.RoomType, data.CheckIn, data.CheckOut, data.Nights, data.TotalAmount),
        Text(data.Currency));

    private static BookingMail FromDatesChanged(EventEnvelope envelope, BookingDatesChangedV1 data) => new(
        envelope.EventId,
        envelope.EventType,
        NotificationKind.Change,
        Required(data.BookingId),
        Required(data.GuestId),
        Stay(data.Current ?? throw new ArgumentException("current is missing.", nameof(data))),
        Text(data.Currency),
        Stay(data.Previous ?? throw new ArgumentException("previous is missing.", nameof(data))));

    private static BookingMail FromCancelled(EventEnvelope envelope, BookingCancelledV1 data) => new(
        envelope.EventId,
        envelope.EventType,
        NotificationKind.Cancellation,
        Required(data.BookingId),
        Required(data.GuestId),
        // booking-cancelled.v1 carries no room number: the e-mail names the room type.
        new StayDetails(string.Empty, Text(data.RoomType), Date(data.CheckIn), Date(data.CheckOut), Positive(data.Nights), data.TotalAmount),
        Text(data.Currency));

    private static StayDetails Stay(BookingStayV1 stay) =>
        Stay(stay.RoomNumber, stay.RoomType, stay.CheckIn, stay.CheckOut, stay.Nights, stay.TotalAmount);

    private static StayDetails Stay(string roomNumber, string roomType, DateOnly checkIn, DateOnly checkOut, int nights, decimal total) =>
        new(Text(roomNumber), Text(roomType), Date(checkIn), Date(checkOut), Positive(nights), total);

    private static string Text(string? value) =>
        string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("A required text is missing.", nameof(value)) : value;

    private static DateOnly Date(DateOnly value) => value == default ? throw new ArgumentException("A date is missing.", nameof(value)) : value;

    private static int Positive(int value) => value > 0 ? value : throw new ArgumentException("Nights must be positive.", nameof(value));

    private static Guid Required(Guid id) => id == Guid.Empty ? throw new ArgumentException("An id is empty.", nameof(id)) : id;
}

/// <summary>
/// An event that can never be handled (malformed, unknown type). <see cref="Reason"/> is a fixed code for the
/// dead-letter header; the messaging adapter sends such a message to the dead-letter queue without retries.
/// </summary>
public sealed class UnprocessableEventException : Exception
{
    public UnprocessableEventException()
        : this("unprocessable", "The event cannot be processed.")
    {
    }

    public UnprocessableEventException(string message)
        : this("unprocessable", message)
    {
    }

    public UnprocessableEventException(string message, Exception innerException)
        : this("unprocessable", message, innerException)
    {
    }

    public UnprocessableEventException(string reason, string message, Exception? innerException = null)
        : base(message, innerException) => Reason = reason;

    public string Reason { get; } = "unprocessable";
}
