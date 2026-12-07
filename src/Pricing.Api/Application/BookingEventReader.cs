using System.Text.Json;
using Booking.Contracts;
using Pricing.Api.Domain;

namespace Pricing.Api.Application;

/// <summary>An event this consumer can never process (malformed, other producer or version, unknown type).</summary>
public sealed class UnprocessableEventException(string reason, string message, Exception? inner = null) : Exception(message, inner)
{
    public string Reason { get; } = reason;
}

/// <summary>
/// Reads the envelope v1 and the three booking events into a <see cref="StayChange"/>: created and dates-changed hold
/// their (current) stay, cancelled releases it. Anything malformed is permanent (<c>schema_invalid</c>,
/// <c>unknown_event_type</c>) and goes to the dead-letter queue without retries.
/// </summary>
public static class BookingEventReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true };

    public static StayChange Read(ReadOnlyMemory<byte> body)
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

    private static StayChange Created(EventEnvelope envelope, BookingCreatedV1 data) =>
        Change(envelope, data.BookingId, data.HotelId, data.RoomType, data.CheckIn, data.CheckOut, cancelled: false);

    private static StayChange DatesChanged(EventEnvelope envelope, BookingDatesChangedV1 data)
    {
        var current = data.Current ?? throw new ArgumentException("current is missing.", nameof(data));
        return Change(envelope, data.BookingId, data.HotelId, current.RoomType, current.CheckIn, current.CheckOut, cancelled: false);
    }

    private static StayChange Cancelled(EventEnvelope envelope, BookingCancelledV1 data) =>
        Change(envelope, data.BookingId, data.HotelId, data.RoomType, data.CheckIn, data.CheckOut, cancelled: true);

    private static StayChange Change(EventEnvelope envelope, Guid bookingId, int hotelId, string? roomType, DateOnly checkIn, DateOnly checkOut, bool cancelled)
    {
        if (bookingId == Guid.Empty || hotelId < 1 || checkIn == default || checkOut <= checkIn)
        {
            throw new ArgumentException("Booking id, hotel id or stay dates are missing or invalid.");
        }

        var type = RoomTypes.All.FirstOrDefault(t => t == roomType)
            ?? throw new ArgumentException("Unknown room type.");
        return new StayChange(bookingId, hotelId, type, checkIn, checkOut, cancelled, envelope.StreamVersion);
    }
}
