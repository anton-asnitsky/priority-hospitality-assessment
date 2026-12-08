using System.Text;
using Booking.Contracts;
using Loyalty.Api.Application;
using Loyalty.Api.Domain;

namespace Loyalty.UnitTests;

public class BookingEventReaderTests
{
    [Fact]
    public void Created_earns_ten_points_per_unit_of_the_total_until_check_out()
    {
        var change = Points(Samples.Created(total: 450.99m));

        change.Kind.ShouldBe(LedgerKinds.Earn);
        change.BookingId.ShouldBe(Samples.BookingId);
        change.GuestId.ShouldBe(Samples.GuestId);
        change.HotelId.ShouldBe(1);
        change.CheckOut.ShouldBe(new DateOnly(2027, 3, 4));
        change.Points.ShouldBe(4509);
        change.Cancelled.ShouldBeFalse();
        change.StreamVersion.ShouldBe(1);
        change.OccurredAt.ShouldBe(Samples.At);
    }

    [Fact]
    public void Dates_changed_holds_the_points_of_the_current_stay()
    {
        var change = Points(Samples.DatesChanged(600m, "2027-03-02", "2027-03-05", version: 2));

        change.Kind.ShouldBe(LedgerKinds.Adjust);
        change.Points.ShouldBe(6000);
        change.CheckOut.ShouldBe(new DateOnly(2027, 3, 5));
        change.StreamVersion.ShouldBe(2);
    }

    [Fact]
    public void Cancelled_holds_no_points()
    {
        var change = Points(Samples.Cancelled(version: 3));

        change.Kind.ShouldBe(LedgerKinds.Reverse);
        change.Points.ShouldBe(0);
        change.Cancelled.ShouldBeTrue();
    }

    [Fact]
    public void Guest_erased_names_the_guest_and_the_time_in_utc()
    {
        var erasedAt = new DateTimeOffset(2027, 2, 12, 23, 0, 0, TimeSpan.FromHours(2));

        var erasure = BookingEventReader.Read(Samples.Erased(erasedAt)).ShouldBeOfType<GuestErasureEvent>();

        erasure.GuestId.ShouldBe(Samples.GuestId);
        erasure.ErasedAt.ShouldBe(erasedAt);
        erasure.ErasedAt.Offset.ShouldBe(TimeSpan.Zero);
    }

    public static TheoryData<byte[], string> Unusable => new()
    {
        { Encoding.UTF8.GetBytes("not json"), "schema_invalid" },
        { Samples.Envelope(BookingEvents.Created, 1, Samples.At, new { }, producer: "loyalty"), "schema_invalid" },
        { Samples.Envelope(BookingEvents.Created, 0, Samples.At, new { }), "schema_invalid" },
        { Samples.Envelope("RoomInventoryChanged", 1, Samples.At, new { }), "unknown_event_type" },
        { Samples.Envelope(BookingEvents.Created, 1, Samples.At, "not an object"), "schema_invalid" },
        { Samples.Envelope(BookingEvents.GuestErased, 1, Samples.At, new { guestId = Guid.Empty, erasedAt = Samples.At, requestedByRole = "Guest", legalHoldRetained = Array.Empty<string>() }), "schema_invalid" },
        { Samples.Created(total: -1m), "schema_invalid" },
        { Samples.Created(total: 10_000_001m), "schema_invalid" },
        { Samples.Created(checkIn: "2027-03-04", checkOut: "2027-03-04"), "schema_invalid" },
        { Samples.Envelope(BookingEvents.Created, 1, Samples.At, new BookingCreatedV1(Samples.BookingId, 1, Samples.GuestId, 5, "201", "Deluxe", new(2027, 3, 1), new(2027, 3, 4), 5, "Confirmed", 100m, "USD", "Static", null)), "schema_invalid" },
        { Samples.Envelope(BookingEvents.Created, 1, Samples.At, new BookingCreatedV1(Samples.BookingId, 1, Samples.GuestId, 5, "201", "Deluxe", new(2027, 3, 1), new(2027, 3, 4), 3, "Confirmed", 100m, "usd", "Static", null)), "schema_invalid" },
        { Samples.Envelope(BookingEvents.Created, 1, Samples.At, new BookingCreatedV1(Samples.BookingId, 0, Samples.GuestId, 5, "201", "Deluxe", new(2027, 3, 1), new(2027, 3, 4), 3, "Confirmed", 100m, "USD", "Static", null)), "schema_invalid" },
        { Samples.Envelope(BookingEvents.Created, 1, Samples.At, new BookingCreatedV1(Samples.BookingId, 1, Guid.Empty, 5, "201", "Deluxe", new(2027, 3, 1), new(2027, 3, 4), 3, "Confirmed", 100m, "USD", "Static", null)), "schema_invalid" },
    };

    [Theory]
    [MemberData(nameof(Unusable))]
    public void Unusable_events_are_permanent_failures(byte[] body, string reason)
    {
        Should.Throw<UnprocessableEventException>(() => BookingEventReader.Read(body)).Reason.ShouldBe(reason);
    }

    private static BookingPointsChange Points(byte[] body) => BookingEventReader.Read(body).ShouldBeOfType<BookingPointsEvent>().Change;
}
