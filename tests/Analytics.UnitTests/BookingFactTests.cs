using Analytics.Api.Domain;

namespace Analytics.UnitTests;

public class BookingFactTests
{
    private static readonly Guid BookingId = Guid.CreateVersion7();
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static readonly DateTimeOffset BookedAt = new(2027, 2, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CancelledAt = new(2027, 2, 3, 8, 0, 0, TimeSpan.Zero);

    private static BookingChange Change(int version, string type = "Deluxe", bool cancelled = false, DateTimeOffset? bookedAt = null, DateTimeOffset? cancelledAt = null) =>
        new(BookingId, 1, type, new(2027, 3, 1), new(2027, 3, 4), 3, 300m, "USD", cancelled, version, bookedAt, cancelledAt);

    [Fact]
    public void Takes_only_newer_versions_for_the_current_state()
    {
        var fact = new BookingFact(BookingId);
        fact.Apply(Change(3, cancelled: true, cancelledAt: CancelledAt), Now).ShouldBeTrue();

        fact.Apply(Change(2, type: "Suite"), Now).ShouldBeFalse();
        fact.Apply(Change(3, cancelled: true, cancelledAt: CancelledAt), Now).ShouldBeFalse();
        fact.Cancelled.ShouldBeTrue();
        fact.RoomType.ShouldBe("Deluxe");
    }

    [Fact]
    public void Keeps_the_booking_time_from_a_late_created_event()
    {
        // The cancellation (version 2) overtook the creation (version 1) on another queue.
        var fact = new BookingFact(BookingId);
        fact.Apply(Change(2, cancelled: true, cancelledAt: CancelledAt), Now).ShouldBeTrue();

        fact.Apply(Change(1, bookedAt: BookedAt), Now.AddSeconds(1)).ShouldBeTrue();

        fact.BookedAt.ShouldBe(BookedAt);
        fact.CancelledAt.ShouldBe(CancelledAt);
        fact.Cancelled.ShouldBeTrue();
        fact.StreamVersion.ShouldBe(2);
        fact.UpdatedAt.ShouldBe(Now.AddSeconds(1));
    }

    [Fact]
    public void One_time_facts_are_never_overwritten()
    {
        var fact = new BookingFact(BookingId);
        fact.Apply(Change(1, bookedAt: BookedAt), Now);

        fact.Apply(Change(1, bookedAt: BookedAt.AddDays(1)), Now).ShouldBeFalse();

        fact.BookedAt.ShouldBe(BookedAt);
    }
}
