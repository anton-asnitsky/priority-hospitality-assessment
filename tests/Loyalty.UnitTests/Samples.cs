using System.Text.Json;
using Booking.Contracts;
using Loyalty.Api.Domain;

namespace Loyalty.UnitTests;

/// <summary>Booking events as booking-api's outbox writes them (envelope v1), and loyalty's own values.</summary>
internal static class Samples
{
    public static readonly Guid GuestId = Guid.Parse("0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3");
    public static readonly Guid BookingId = Guid.Parse("0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d");
    public static readonly DateTimeOffset At = new(2027, 2, 10, 9, 30, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static byte[] Created(decimal total = 450m, string checkIn = "2027-03-01", string checkOut = "2027-03-04", int version = 1) =>
        Envelope(BookingEvents.Created, version, At, new BookingCreatedV1(
            BookingId, 1, GuestId, 5, "201", "Deluxe", DateOnly.Parse(checkIn, null), DateOnly.Parse(checkOut, null), Nights(checkIn, checkOut),
            "Confirmed", total, "USD", "Static", null));

    public static byte[] DatesChanged(decimal total, string checkIn, string checkOut, int version)
    {
        var current = new BookingStayV1(9, "301", "Suite", DateOnly.Parse(checkIn, null), DateOnly.Parse(checkOut, null), Nights(checkIn, checkOut), total);
        var previous = new BookingStayV1(5, "201", "Deluxe", new(2027, 3, 1), new(2027, 3, 4), 3, 450m);
        return Envelope(BookingEvents.DatesChanged, version, At, new BookingDatesChangedV1(BookingId, 1, GuestId, current, previous, "USD", "Static", null));
    }

    public static byte[] Cancelled(int version, decimal total = 450m) =>
        Envelope(BookingEvents.Cancelled, version, At, new BookingCancelledV1(
            BookingId, 1, GuestId, 5, "Deluxe", new(2027, 3, 1), new(2027, 3, 4), 3, total, "USD", At, "Guest"));

    public static byte[] Erased(DateTimeOffset erasedAt) =>
        Envelope(BookingEvents.GuestErased, 1, erasedAt, new GuestErasedV1(GuestId, erasedAt, "Guest", ["bookings"]));

    public static byte[] Envelope(string type, int version, DateTimeOffset occurredAt, object data, string producer = BookingEvents.Producer) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            eventId = Guid.CreateVersion7(),
            eventType = type,
            version = 1,
            occurredAt,
            correlationId = "test",
            causationId = (string?)null,
            producer,
            streamId = BookingEvents.StreamId(BookingId),
            streamVersion = version,
            data,
        }, Json);

    /// <summary>A change as the reader produces it.</summary>
    public static BookingPointsChange Change(
        int points, int version, string checkOut = "2027-03-04", bool cancelled = false, Guid? bookingId = null, string kind = LedgerKinds.Earn) =>
        new(Guid.CreateVersion7(), kind, bookingId ?? BookingId, GuestId, 1, DateOnly.Parse(checkOut, null), points, cancelled, version, At);

    private static int Nights(string checkIn, string checkOut) =>
        DateOnly.Parse(checkOut, null).DayNumber - DateOnly.Parse(checkIn, null).DayNumber;
}
