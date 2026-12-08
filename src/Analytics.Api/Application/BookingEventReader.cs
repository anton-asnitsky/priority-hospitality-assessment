using System.Text.Json;
using Analytics.Api.Domain;
using Booking.Contracts;

namespace Analytics.Api.Application;

/// <summary>An event this consumer can never process (malformed, other producer or version, unknown type).</summary>
public sealed class UnprocessableEventException(string reason, string message, Exception? inner = null) : Exception(message, inner)
{
    public string Reason { get; } = reason;
}

/// <summary>
/// Reads the envelope v1 and the three booking events into a <see cref="BookingChange"/>. Created carries the booking
/// time (<c>occurredAt</c>), dates-changed the current stay, cancelled the cancellation time. Only ids, dates, room type
/// and amounts are read: the guest id in the payload is never stored. Anything malformed is permanent
/// (<c>schema_invalid</c>, <c>unknown_event_type</c>) and goes to the dead-letter queue without retries.
/// </summary>
public static class BookingEventReader
{
    private const int MaxNights = 366;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true };

    public static BookingChange Read(ReadOnlyMemory<byte> body)
    {
        EventEnvelope envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<EventEnvelope>(body.Span, Json) ?? throw new JsonException("Empty envelope.");
        }
        catch (JsonException ex)
        {
            throw new UnprocessableEventException("schema_invalid", "The envelope is not valid JSON of envelope v1.", ex);
        }

        if (envelope.EventId == Guid.Empty || envelope.Producer != BookingEvents.Producer || envelope.Version != 1 || envelope.StreamVersion < 1)
        {
            throw new UnprocessableEventException("schema_invalid", "The envelope is not a booking event of version 1.");
        }

        try
        {
            return envelope.EventType switch
            {
                BookingEvents.Created => Created(envelope, Data<BookingCreatedV1>(envelope)),
                BookingEvents.DatesChanged => DatesChanged(envelope, Data<BookingDatesChangedV1>(envelope)),
                BookingEvents.Cancelled => Cancelled(envelope, Data<BookingCancelledV1>(envelope)),
                _ => throw new UnprocessableEventException("unknown_event_type", "This consumer does not handle the event type."),
            };
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new UnprocessableEventException("schema_invalid", "The event data does not match its schema.", ex);
        }
    }

    private static T Data<T>(EventEnvelope envelope) =>
        envelope.Data.ValueKind == JsonValueKind.Object
            ? envelope.Data.Deserialize<T>(Json) ?? throw new JsonException("Empty event data.")
            : throw new JsonException("Event data is not an object.");

    private static BookingChange Created(EventEnvelope envelope, BookingCreatedV1 data) =>
        Change(envelope, data.BookingId, data.HotelId, data.RoomType, data.CheckIn, data.CheckOut, data.Nights, data.TotalAmount,
            data.Currency, cancelled: false, bookedAt: envelope.OccurredAt.ToUniversalTime(), cancelledAt: null);

    private static BookingChange DatesChanged(EventEnvelope envelope, BookingDatesChangedV1 data)
    {
        var current = data.Current ?? throw new ArgumentException("current is missing.", nameof(data));
        return Change(envelope, data.BookingId, data.HotelId, current.RoomType, current.CheckIn, current.CheckOut, current.Nights,
            current.TotalAmount, data.Currency, cancelled: false, bookedAt: null, cancelledAt: null);
    }

    private static BookingChange Cancelled(EventEnvelope envelope, BookingCancelledV1 data) =>
        Change(envelope, data.BookingId, data.HotelId, data.RoomType, data.CheckIn, data.CheckOut, data.Nights, data.TotalAmount,
            data.Currency, cancelled: true, bookedAt: null, cancelledAt: (data.CancelledAt == default ? envelope.OccurredAt : data.CancelledAt).ToUniversalTime());

    private static BookingChange Change(
        EventEnvelope envelope, Guid bookingId, int hotelId, string? roomType, DateOnly checkIn, DateOnly checkOut, int nights,
        decimal total, string? currency, bool cancelled, DateTimeOffset? bookedAt, DateTimeOffset? cancelledAt)
    {
        if (bookingId == Guid.Empty || hotelId < 1 || checkIn == default || checkOut <= checkIn)
        {
            throw new ArgumentException("Booking id, hotel id or stay dates are missing or invalid.");
        }

        if (nights != checkOut.DayNumber - checkIn.DayNumber || nights > MaxNights)
        {
            throw new ArgumentException("Nights do not match the stay dates.");
        }

        if (total is < 0 or > 10_000_000m || currency is not { Length: 3 } || !currency.All(char.IsAsciiLetterUpper))
        {
            throw new ArgumentException("Amount or currency is invalid.");
        }

        var type = RoomTypes.All.FirstOrDefault(t => t == roomType)
            ?? throw new ArgumentException("Unknown room type.");
        return new BookingChange(bookingId, hotelId, type, checkIn, checkOut, nights, total, currency, cancelled, envelope.StreamVersion,
            bookedAt, cancelledAt);
    }
}
