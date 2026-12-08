using System.Text;
using System.Text.Json;
using Analytics.Api.Application;
using Analytics.Api.Domain;

namespace Analytics.UnitTests;

public class BookingEventReaderTests
{
    private static readonly Guid BookingId = Guid.Parse("0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d");
    private static readonly DateTimeOffset At = new(2027, 2, 10, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Created_holds_the_stay_amount_and_booking_time()
    {
        var change = BookingEventReader.Read(Samples.Created(BookingId, "Deluxe", "2027-03-01", "2027-03-04", version: 1, At));

        change.ShouldBe(new BookingChange(BookingId, 1, "Deluxe", new(2027, 3, 1), new(2027, 3, 4), 3, 450m, "USD",
            Cancelled: false, StreamVersion: 1, BookedAt: At, CancelledAt: null));
    }

    [Fact]
    public void Dates_changed_holds_the_current_stay_and_no_one_time_fact()
    {
        var change = BookingEventReader.Read(Samples.DatesChanged(BookingId, "Suite", "2027-03-02", "2027-03-05", version: 2, At));

        change.ShouldBe(new BookingChange(BookingId, 1, "Suite", new(2027, 3, 2), new(2027, 3, 5), 3, 600m, "USD",
            Cancelled: false, StreamVersion: 2, BookedAt: null, CancelledAt: null));
    }

    [Fact]
    public void Cancelled_holds_the_cancellation_time_in_utc()
    {
        var cancelledAt = new DateTimeOffset(2027, 2, 12, 23, 0, 0, TimeSpan.FromHours(2));

        var change = BookingEventReader.Read(Samples.Cancelled(BookingId, "Deluxe", "2027-03-01", "2027-03-04", version: 3, cancelledAt));

        change.Cancelled.ShouldBeTrue();
        change.CancelledAt.ShouldBe(cancelledAt);
        change.CancelledAt!.Value.Offset.ShouldBe(TimeSpan.Zero);
        change.BookedAt.ShouldBeNull();
    }

    [Fact]
    public void The_guest_id_is_not_read()
    {
        typeof(BookingChange).GetProperties().Select(p => p.Name).ShouldNotContain("GuestId");
    }

    [Theory]
    [InlineData("not json", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":2,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"booking","streamId":"booking-x","streamVersion":1,"data":{}}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"loyalty","streamId":"booking-x","streamVersion":1,"data":{}}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"booking","streamId":"booking-x","streamVersion":0,"data":{}}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"GuestErased","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"booking","streamId":"booking-x","streamVersion":1,"data":{}}""", "unknown_event_type")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"booking","streamId":"booking-x","streamVersion":1,"data":{"bookingId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","hotelId":1,"roomType":"Penthouse","checkIn":"2027-03-01","checkOut":"2027-03-02","nights":1,"totalAmount":100,"currency":"USD"}}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"booking","streamId":"booking-x","streamVersion":1,"data":{"bookingId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","hotelId":1,"roomType":"Suite","checkIn":"2027-03-02","checkOut":"2027-03-02","nights":0,"totalAmount":0,"currency":"USD"}}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"booking","streamId":"booking-x","streamVersion":1,"data":{"bookingId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","hotelId":1,"roomType":"Suite","checkIn":"2027-03-01","checkOut":"2027-03-03","nights":5,"totalAmount":200,"currency":"USD"}}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"booking","streamId":"booking-x","streamVersion":1,"data":{"bookingId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","hotelId":1,"roomType":"Suite","checkIn":"2027-03-01","checkOut":"2027-03-03","nights":2,"totalAmount":-1,"currency":"USD"}}""", "schema_invalid")]
    [InlineData("""{"eventId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","eventType":"BookingCreated","version":1,"occurredAt":"2027-01-01T00:00:00Z","correlationId":"c","producer":"booking","streamId":"booking-x","streamVersion":1,"data":{"bookingId":"0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d","hotelId":1,"roomType":"Suite","checkIn":"2027-03-01","checkOut":"2027-03-03","nights":2,"totalAmount":200,"currency":"usd"}}""", "schema_invalid")]
    public void Unusable_events_are_permanent_failures(string body, string reason)
    {
        Should.Throw<UnprocessableEventException>(() => BookingEventReader.Read(Encoding.UTF8.GetBytes(body))).Reason.ShouldBe(reason);
    }
}

/// <summary>Booking events as booking-api's outbox writes them (envelope v1).</summary>
internal static class Samples
{
    public static byte[] Created(Guid bookingId, string roomType, string checkIn, string checkOut, int version, DateTimeOffset occurredAt) =>
        Envelope("BookingCreated", bookingId, version, occurredAt, new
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
            totalAmount = 450m,
            currency = "USD",
            priceSource = "Static",
        });

    public static byte[] DatesChanged(Guid bookingId, string roomType, string checkIn, string checkOut, int version, DateTimeOffset occurredAt)
    {
        var current = new { roomId = 9, roomNumber = "301", roomType, checkIn, checkOut, nights = 3, totalAmount = 600m };
        var previous = new { roomId = 5, roomNumber = "201", roomType = "Deluxe", checkIn = "2027-03-01", checkOut = "2027-03-04", nights = 3, totalAmount = 450m };
        return Envelope("BookingDatesChanged", bookingId, version, occurredAt, new
        {
            bookingId,
            hotelId = 1,
            guestId = Guid.CreateVersion7(),
            current,
            previous,
            currency = "USD",
            priceSource = "Static",
        });
    }

    public static byte[] Cancelled(Guid bookingId, string roomType, string checkIn, string checkOut, int version, DateTimeOffset cancelledAt) =>
        Envelope("BookingCancelled", bookingId, version, cancelledAt, new
        {
            bookingId,
            hotelId = 1,
            guestId = Guid.CreateVersion7(),
            roomId = 5,
            roomType,
            checkIn,
            checkOut,
            nights = 3,
            totalAmount = 450m,
            currency = "USD",
            cancelledAt,
        });

    private static byte[] Envelope(string type, Guid bookingId, int version, DateTimeOffset occurredAt, object data) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            eventId = Guid.CreateVersion7(),
            eventType = type,
            version = 1,
            occurredAt,
            correlationId = "test",
            causationId = (string?)null,
            producer = "booking",
            streamId = $"booking-{bookingId}",
            streamVersion = version,
            data,
        });
}
