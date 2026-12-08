using Booking.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Notification.Worker.Application;

namespace Notification.UnitTests;

/// <summary>F-62 (ADR 0015 step 4): <c>GuestErased</c> deletes the guest's send log, exactly once.</summary>
public class PurgeErasedGuestTests
{
    private readonly NotifyGuestTests.FakeStore _store = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GuestErasure Erasure(Guid? eventId = null) =>
        EnvelopeReader.ReadEvent(Samples.Envelope(
            BookingEvents.GuestErased, Samples.GuestErased(), eventId, streamId: $"guest-{Samples.GuestId}")).ShouldBeOfType<GuestErasure>();

    [Fact]
    public async Task Deletes_the_guests_send_log_rows()
    {
        var erasure = Erasure();

        await new PurgeErasedGuest(_store, NullLogger<PurgeErasedGuest>.Instance).HandleAsync(erasure, Ct);

        erasure.GuestId.ShouldBe(Samples.GuestId);
        _store.Purged.ShouldBe([Samples.GuestId]);
        _store.Processed.ShouldContain(erasure.EventId);
    }

    [Fact]
    public async Task A_duplicate_does_nothing()
    {
        var erasure = Erasure();
        _store.Processed.Add(erasure.EventId);

        await new PurgeErasedGuest(_store, NullLogger<PurgeErasedGuest>.Instance).HandleAsync(erasure, Ct);

        _store.Purged.ShouldBeEmpty();
    }

    [Fact]
    public void An_erasure_on_another_stream_is_rejected()
    {
        var body = Samples.Envelope(BookingEvents.GuestErased, Samples.GuestErased(), streamId: $"guest-{Guid.CreateVersion7()}");

        Should.Throw<UnprocessableEventException>(() => EnvelopeReader.ReadEvent(body)).Reason.ShouldBe("schema_invalid");
    }

    [Fact]
    public void A_guest_erasure_is_not_a_booking_mail()
    {
        var body = Samples.Envelope(BookingEvents.GuestErased, Samples.GuestErased(), streamId: $"guest-{Samples.GuestId}");

        Should.Throw<UnprocessableEventException>(() => EnvelopeReader.Read(body)).Reason.ShouldBe("unknown_event_type");
    }
}
