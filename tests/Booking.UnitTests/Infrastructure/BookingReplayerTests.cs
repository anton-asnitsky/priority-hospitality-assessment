using Booking.Contracts;
using Booking.Domain.Bookings;
using Booking.Domain.Common;
using Booking.Domain.Rooms;
using Booking.Infrastructure.EventStore;

namespace Booking.UnitTests.Infrastructure;

/// <summary>F-54: the stored payloads round-trip and a stream folds into the booking's state, or fails loudly.</summary>
public class BookingReplayerTests
{
    private static readonly DateTimeOffset Created = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid BookingId = Guid.CreateVersion7();
    private static readonly Guid GuestId = Guid.CreateVersion7();
    private static readonly DateOnly In = new(2027, 1, 10);
    private static readonly DateOnly Out = new(2027, 1, 13);

    [Fact]
    public void Created_changed_and_cancelled_fold_into_the_final_state()
    {
        var stream = Stream(
            new BookingCreated(BookingId, GuestId, 6, In, Out, 300m, Created),
            new BookingUpdated(
                BookingId, GuestId, new BookingStay(6, In, Out, 300m), new BookingStay(7, In, Out.AddDays(1), 480m, PriceSource: PriceSource.PricingService),
                Created.AddHours(1)),
            new BookingCancelled(BookingId, GuestId, 7, In, Out.AddDays(1), Created.AddHours(2)));

        var state = BookingReplayer.Fold(stream);

        state.ShouldBe(new BookingSnapshot(
            BookingId, GuestId, 7, Room.DefaultHotelId, In, Out.AddDays(1), BookingStatus.Cancelled, 480m, PriceSource.PricingService,
            Created, Created.AddHours(2)));
    }

    [Fact]
    public void An_imported_baseline_starts_a_stream()
    {
        var imported = new BookingImported(
            BookingId, GuestId, 2, 1, In, Out, BookingStatus.Confirmed, 300m, PriceSource.Fallback, Created, Created.AddDays(1));
        var stream = new List<StoredEvent> { Stored(4, StoredEventTypes.BookingImported, System.Text.Json.JsonSerializer.Serialize(imported, StoredEventSerializer.Json)) };
        stream.Add(Stored(5, new BookingCancelled(BookingId, GuestId, 2, In, Out, Created.AddDays(2))));

        var state = BookingReplayer.Fold(stream);

        state.Status.ShouldBe(BookingStatus.Cancelled);
        state.PriceSource.ShouldBe(PriceSource.Fallback);
        state.CreatedAt.ShouldBe(Created);
        state.UpdatedAt.ShouldBe(Created.AddDays(2));
    }

    [Fact]
    public void Timestamps_are_compared_at_storage_precision()
    {
        var precise = Created.AddTicks(7);

        var state = BookingReplayer.Fold(Stream(new BookingCreated(BookingId, GuestId, 6, In, Out, 300m, precise)));

        state.CreatedAt.ShouldBe(Created);
    }

    [Fact]
    public void A_gap_in_the_stream_fails()
    {
        var stream = Stream(new BookingCreated(BookingId, GuestId, 6, In, Out, 300m, Created));
        stream.Add(Stored(3, new BookingCancelled(BookingId, GuestId, 6, In, Out, Created)));

        Should.Throw<InvalidOperationException>(() => BookingReplayer.Fold(stream)).Message.ShouldContain("gap");
    }

    [Fact]
    public void A_stream_must_start_with_created_or_imported()
    {
        var stream = Stream(new BookingCancelled(BookingId, GuestId, 6, In, Out, Created));

        Should.Throw<InvalidOperationException>(() => BookingReplayer.Fold(stream));
    }

    [Fact]
    public void An_event_of_another_booking_fails()
    {
        var stream = Stream(
            new BookingCreated(BookingId, GuestId, 6, In, Out, 300m, Created),
            new BookingCancelled(Guid.CreateVersion7(), GuestId, 6, In, Out, Created));

        Should.Throw<InvalidOperationException>(() => BookingReplayer.Fold(stream));
    }

    [Fact]
    public void An_empty_stream_fails() => Should.Throw<InvalidOperationException>(() => BookingReplayer.Fold([]));

    [Fact]
    public void An_unknown_event_version_has_no_upcaster()
    {
        var stored = Stored(1, new BookingCreated(BookingId, GuestId, 6, In, Out, 300m, Created));
        stored.EventVersion = 2;

        Should.Throw<NotSupportedException>(() => StoredEventSerializer.Deserialize(stored));
    }

    [Fact]
    public void An_unknown_event_type_fails()
    {
        var stored = Stored(1, "BookingTeleported", "{}");

        Should.Throw<NotSupportedException>(() => StoredEventSerializer.Deserialize(stored));
    }

    [Fact]
    public void Payloads_round_trip_with_enums_as_names()
    {
        var changed = new BookingUpdated(
            BookingId, GuestId, new BookingStay(6, In, Out, 300m), new BookingStay(7, In, Out, 450m, PriceSource: PriceSource.PricingService), Created);

        var (type, data) = StoredEventSerializer.Serialize(changed);

        type.ShouldBe(StoredEventTypes.BookingDatesChanged);
        data.ShouldContain("\"priceSource\":\"PricingService\"");
        StoredEventSerializer.Deserialize(Stored(1, type, data)).ShouldBe(changed);
    }

    private static List<StoredEvent> Stream(params IDomainEvent[] events) =>
        events.Select((e, i) => Stored(i + 1, e)).ToList();

    private static StoredEvent Stored(int version, IDomainEvent domainEvent)
    {
        var (type, data) = StoredEventSerializer.Serialize(domainEvent);
        return Stored(version, type, data);
    }

    private static StoredEvent Stored(int version, string type, string data) => new()
    {
        StreamId = BookingEvents.StreamId(BookingId),
        StreamVersion = version,
        EventId = Guid.CreateVersion7(),
        EventType = type,
        Data = data,
        Metadata = "{}",
        OccurredAt = Created,
    };
}
