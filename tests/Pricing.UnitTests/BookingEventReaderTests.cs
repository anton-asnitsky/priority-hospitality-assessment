using System.Text;
using System.Text.Json;
using Pricing.Api.Application;
using Pricing.Api.Domain;

namespace Pricing.UnitTests;

public class BookingEventReaderTests
{
    private static readonly Guid BookingId = Guid.Parse("0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d");

    [Fact]
    public void Created_holds_the_stay()
    {
        var change = BookingEventReader.Read(Samples.Created(BookingId, "Deluxe", "2027-03-01", "2027-03-04", version: 1));

        change.ShouldBe(new StayChange(BookingId, 1, "Deluxe", new(2027, 3, 1), new(2027, 3, 4), Cancelled: false, StreamVersion: 1));
    }

    [Fact]
    public void Dates_changed_holds_the_current_stay()
    {
        var change = BookingEventReader.Read(Samples.DatesChanged(BookingId, "Suite", "2027-03-02", "2027-03-05", version: 2));

        change.ShouldBe(new StayChange(BookingId, 1, "Suite", new(2027, 3, 2), new(2027, 3, 5), Cancelled: false, StreamVersion: 2));
    }

    [Fact]
    public void Cancelled_releases_the_stay()
    {
        BookingEventReader.Read(Samples.Cancelled(BookingId, "Deluxe", "2027-03-01", "2027-03-04", version: 3)).Cancelled.ShouldBeTrue();
    }

    [Theory]
    [InlineData("not json", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":2,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"booking","streamId":"booking-x","streamVersion":1,"data":{}}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"loyalty","streamId":"booking-x","streamVersion":1,"data":{}}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"booking","streamId":"booking-x","streamVersion":0,"data":{}}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"GuestErased","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"booking","streamId":"booking-x","streamVersion":1,"data":{}}""", "unknown_event_type")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"booking","streamId":"booking-x","streamVersion":1,"data":{"bookingId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","hotelId":1,"roomType":"Penthouse","checkIn":"2027-03-01","checkOut":"2027-03-02"}}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"booking","streamId":"booking-x","streamVersion":1,"data":{"bookingId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","hotelId":1,"roomType":"Suite","checkIn":"2027-03-02","checkOut":"2027-03-02"}}""", "schema_invalid")]
    public void Unusable_events_are_permanent_failures(string body, string reason)
    {
        Should.Throw<UnprocessableEventException>(() => BookingEventReader.Read(Encoding.UTF8.GetBytes(body))).Reason.ShouldBe(reason);
    }

    [Fact]
    public void A_stay_takes_only_newer_versions()
    {
        var now = DateTimeOffset.UnixEpoch;
        var stay = new BookedStay(BookingId, 1, "Deluxe", new(2027, 3, 1), new(2027, 3, 4), cancelled: true, streamVersion: 3, now);

        stay.Apply(1, "Deluxe", new(2027, 3, 1), new(2027, 3, 4), cancelled: false, streamVersion: 1, now).ShouldBeFalse();
        stay.Apply(1, "Deluxe", new(2027, 3, 1), new(2027, 3, 4), cancelled: false, streamVersion: 3, now).ShouldBeFalse();
        stay.Cancelled.ShouldBeTrue();
        stay.Apply(1, "Suite", new(2027, 3, 5), new(2027, 3, 6), cancelled: false, streamVersion: 4, now).ShouldBeTrue();
        stay.RoomType.ShouldBe("Suite");
        stay.StreamVersion.ShouldBe(4);
    }
}

/// <summary>Booking events as booking-api's outbox writes them (envelope v1).</summary>
internal static class Samples
{
    public static byte[] Created(Guid bookingId, string roomType, string checkIn, string checkOut, int version) =>
        Envelope("BookingCreated", bookingId, version, new
        {
            bookingId,
            hotelId = 1,
            guestId = Guid.CreateVersion7(),
            roomId = 5,
            roomNumber = "201",
            roomType,
            checkIn,
            checkOut,
            nights = 3,
            status = "Confirmed",
            totalAmount = 300m,
            currency = "USD",
            priceSource = "Static",
        });

    public static byte[] DatesChanged(Guid bookingId, string roomType, string checkIn, string checkOut, int version)
    {
        var stay = new { roomId = 9, roomNumber = "301", roomType, checkIn, checkOut, nights = 3, totalAmount = 300m };
        return Envelope("BookingDatesChanged", bookingId, version, new
        {
            bookingId,
            hotelId = 1,
            guestId = Guid.CreateVersion7(),
            current = stay,
            previous = stay,
            currency = "USD",
            priceSource = "Static",
        });
    }

    public static byte[] Cancelled(Guid bookingId, string roomType, string checkIn, string checkOut, int version) =>
        Envelope("BookingCancelled", bookingId, version, new
        {
            bookingId,
            hotelId = 1,
            guestId = Guid.CreateVersion7(),
            roomId = 5,
            roomType,
            checkIn,
            checkOut,
            nights = 3,
            totalAmount = 300m,
            currency = "USD",
            priceSource = "Static",
        });

    private static byte[] Envelope(string type, Guid bookingId, int version, object data) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            eventId = Guid.CreateVersion7(),
            eventType = type,
            version = 1,
            occurredAt = DateTimeOffset.UtcNow,
            correlationId = "test",
            causationId = (string?)null,
            producer = "booking",
            streamId = $"booking-{bookingId}",
            streamVersion = version,
            data,
        });
}
