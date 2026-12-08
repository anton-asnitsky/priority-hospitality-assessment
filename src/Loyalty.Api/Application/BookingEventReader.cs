using System.Text.Json;
using Booking.Contracts;
using Loyalty.Api.Domain;

namespace Loyalty.Api.Application;

/// <summary>An event this consumer can never process (malformed, other producer or version, unknown type).</summary>
public sealed class UnprocessableEventException(string reason, string message, Exception? inner = null) : Exception(message, inner)
{
    public string Reason { get; } = reason;
}

/// <summary>A delivery as loyalty needs it.</summary>
public abstract record LoyaltyEvent;

public sealed record BookingPointsEvent(BookingPointsChange Change) : LoyaltyEvent;

public sealed record GuestErasureEvent(Guid GuestId, DateTimeOffset ErasedAt) : LoyaltyEvent;

/// <summary>
/// Reads the envelope v1 and the booking events loyalty consumes (services.md 6.5). Only ids, the stay end and the
/// total are read. Points are 10 per whole unit of the booking's total; a cancelled booking holds none. Anything
/// malformed is permanent (<c>schema_invalid</c>, <c>unknown_event_type</c>) and dead-letters without retries.
/// </summary>
public static class BookingEventReader
{
    private const int MaxNights = 366;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true };

    public static LoyaltyEvent Read(ReadOnlyMemory<byte> body)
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
                BookingEvents.GuestErased => Erased(envelope, Data<GuestErasedV1>(envelope)),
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

    private static BookingPointsEvent Created(EventEnvelope envelope, BookingCreatedV1 data) =>
        Change(envelope, LedgerKinds.Earn, data.BookingId, data.GuestId, data.HotelId, data.CheckIn, data.CheckOut, data.Nights, data.TotalAmount,
            data.Currency, cancelled: false);

    private static BookingPointsEvent DatesChanged(EventEnvelope envelope, BookingDatesChangedV1 data)
    {
        var current = data.Current ?? throw new ArgumentException("current is missing.", nameof(data));
        return Change(envelope, LedgerKinds.Adjust, data.BookingId, data.GuestId, data.HotelId, current.CheckIn, current.CheckOut, current.Nights,
            current.TotalAmount, data.Currency, cancelled: false);
    }

    private static BookingPointsEvent Cancelled(EventEnvelope envelope, BookingCancelledV1 data) =>
        Change(envelope, LedgerKinds.Reverse, data.BookingId, data.GuestId, data.HotelId, data.CheckIn, data.CheckOut, data.Nights, data.TotalAmount,
            data.Currency, cancelled: true);

    private static GuestErasureEvent Erased(EventEnvelope envelope, GuestErasedV1 data)
    {
        if (data.GuestId == Guid.Empty)
        {
            throw new ArgumentException("guestId is missing.", nameof(data));
        }

        return new GuestErasureEvent(data.GuestId, (data.ErasedAt == default ? envelope.OccurredAt : data.ErasedAt).ToUniversalTime());
    }

    private static BookingPointsEvent Change(
        EventEnvelope envelope, string kind, Guid bookingId, Guid guestId, int hotelId, DateOnly checkIn, DateOnly checkOut, int nights,
        decimal total, string? currency, bool cancelled)
    {
        if (bookingId == Guid.Empty || guestId == Guid.Empty || hotelId < 1 || checkIn == default || checkOut <= checkIn)
        {
            throw new ArgumentException("Booking id, guest id, hotel id or stay dates are missing or invalid.");
        }

        if (nights != checkOut.DayNumber - checkIn.DayNumber || nights > MaxNights)
        {
            throw new ArgumentException("Nights do not match the stay dates.");
        }

        if (total is < 0 or > 10_000_000m || currency is not { Length: 3 } || !currency.All(char.IsAsciiLetterUpper))
        {
            throw new ArgumentException("Amount or currency is invalid.");
        }

        return new BookingPointsEvent(new BookingPointsChange(
            envelope.EventId, kind, bookingId, guestId, hotelId, checkOut, cancelled ? 0 : Points.ForAmount(total), cancelled,
            envelope.StreamVersion, envelope.OccurredAt.ToUniversalTime()));
    }
}
