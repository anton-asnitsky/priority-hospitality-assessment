using System.Text;
using System.Text.Json;
using Booking.Contracts;

namespace Notification.UnitTests;

/// <summary>Envelopes as booking-api's OutboxWriter writes them (Web JSON defaults: camelCase).</summary>
public static class Samples
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static readonly Guid BookingId = Guid.Parse("01a24f44-0000-7000-8000-000000000001");
    public static readonly Guid GuestId = Guid.Parse("0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3");

    public static BookingCreatedV1 Created() => new(
        BookingId, 1, GuestId, 3, "103", "Standard", new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 4), 3, "Confirmed", 300m, "USD", "Static", "Guest");

    public static BookingDatesChangedV1 DatesChanged() => new(
        BookingId,
        1,
        GuestId,
        new BookingStayV1(5, "201", "Deluxe", new DateOnly(2027, 3, 2), new DateOnly(2027, 3, 3), 1, 100m),
        new BookingStayV1(3, "103", "Standard", new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 4), 3, 300m),
        "USD",
        "Static",
        "Staff");

    public static BookingCancelledV1 Cancelled() => new(
        BookingId, 1, GuestId, 3, "Suite", new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 4), 3, 300m, "USD", DateTimeOffset.UnixEpoch, "Guest");

    public static GuestErasedV1 GuestErased() => new(GuestId, DateTimeOffset.UnixEpoch, "Guest", ["Bookings", "AuditLog"]);

    public static byte[] Envelope(
        string eventType, object data, Guid? eventId = null, string producer = BookingEvents.Producer, int version = 1, string? streamId = null) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new EventEnvelope(
                eventId ?? Guid.CreateVersion7(),
                eventType,
                version,
                DateTimeOffset.UtcNow,
                "corr-1",
                null,
                producer,
                streamId ?? BookingEvents.StreamId(BookingId),
                1,
                JsonSerializer.SerializeToElement(data, data.GetType(), Json)),
            Json));
}
