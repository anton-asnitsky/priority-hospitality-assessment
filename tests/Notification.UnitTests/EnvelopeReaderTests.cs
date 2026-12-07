using System.Text;
using Booking.Contracts;
using Notification.Worker.Application;
using Notification.Worker.Domain;

namespace Notification.UnitTests;

public class EnvelopeReaderTests
{
    [Fact]
    public void Booking_created_becomes_a_confirmation()
    {
        var eventId = Guid.CreateVersion7();

        var mail = EnvelopeReader.Read(Samples.Envelope(BookingEvents.Created, Samples.Created(), eventId));

        mail.EventId.ShouldBe(eventId);
        mail.Kind.ShouldBe(NotificationKind.Confirmation);
        mail.BookingId.ShouldBe(Samples.BookingId);
        mail.GuestId.ShouldBe(Samples.GuestId);
        mail.Stay.ShouldBe(new StayDetails("103", "Standard", new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 4), 3, 300m));
        mail.Currency.ShouldBe("USD");
        mail.PreviousStay.ShouldBeNull();
    }

    [Fact]
    public void Optional_members_may_be_missing()
    {
        // booking-api omits createdByRole when it is null (JsonIgnore WhenWritingNull).
        var mail = EnvelopeReader.Read(Samples.Envelope(BookingEvents.Created, Samples.Created() with { CreatedByRole = null }));

        mail.Kind.ShouldBe(NotificationKind.Confirmation);
    }

    [Fact]
    public void Dates_changed_becomes_a_change_with_the_previous_stay()
    {
        var mail = EnvelopeReader.Read(Samples.Envelope(BookingEvents.DatesChanged, Samples.DatesChanged()));

        mail.Kind.ShouldBe(NotificationKind.Change);
        mail.Stay.RoomNumber.ShouldBe("201");
        mail.PreviousStay!.RoomNumber.ShouldBe("103");
    }

    [Fact]
    public void Booking_cancelled_becomes_a_cancellation()
    {
        var mail = EnvelopeReader.Read(Samples.Envelope(BookingEvents.Cancelled, Samples.Cancelled()));

        mail.Kind.ShouldBe(NotificationKind.Cancellation);
        mail.Stay.RoomType.ShouldBe("Suite");
    }

    public static TheoryData<byte[], string> Unprocessable => new()
    {
        { Encoding.UTF8.GetBytes("not json"), "schema_invalid" },
        { Encoding.UTF8.GetBytes("{}"), "schema_invalid" },
        { Samples.Envelope(BookingEvents.Created, Samples.Created(), producer: "loyalty"), "schema_invalid" },
        { Samples.Envelope(BookingEvents.Created, Samples.Created(), version: 2), "schema_invalid" },
        { Samples.Envelope(BookingEvents.Created, new { bookingId = Samples.BookingId }), "schema_invalid" },
        { Samples.Envelope(BookingEvents.Created, Samples.Created() with { GuestId = Guid.Empty }), "schema_invalid" },
        { Samples.Envelope(BookingEvents.Created, Samples.Created() with { RoomNumber = null! }), "schema_invalid" },
        { Samples.Envelope(BookingEvents.Created, new { bookingId = Samples.BookingId, guestId = Samples.GuestId, roomNumber = "1", roomType = "Suite", currency = "USD" }), "schema_invalid" },
        { Samples.Envelope(BookingEvents.Cancelled, Samples.Cancelled() with { Currency = "" }), "schema_invalid" },
        { Samples.Envelope("RoomInventoryChanged", new { roomId = 1 }), "unknown_event_type" },
    };

    [Theory]
    [MemberData(nameof(Unprocessable))]
    public void Malformed_or_foreign_messages_are_unprocessable(byte[] body, string reason) =>
        Should.Throw<UnprocessableEventException>(() => EnvelopeReader.Read(body)).Reason.ShouldBe(reason);
}
