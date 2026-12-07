using Booking.Domain.Bookings;
using Booking.Domain.Rooms;
using Booking.Infrastructure.EventStore;
using Booking.Infrastructure.ReadModels;

namespace Booking.UnitTests.Infrastructure;

/// <summary>F-55: the rows both the inline projection and the rebuild write for one booking state.</summary>
public class ReadModelRowsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);
    private static readonly Room Deluxe = new(6, "202", RoomType.Deluxe);

    [Fact]
    public void A_confirmed_booking_holds_each_night_up_to_check_out()
    {
        var booking = Snapshot(BookingStatus.Confirmed);

        var (history, nights) = ReadModelRows.For(booking, Deluxe);

        nights.Select(n => n.Night).ShouldBe([new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 11), new DateOnly(2027, 1, 12)]);
        nights.ShouldAllBe(n => n.RoomId == 6 && n.BookingId == booking.Id);
        history.Nights.ShouldBe(3);
        history.RoomNumber.ShouldBe("202");
        history.RoomType.ShouldBe(RoomType.Deluxe);
        history.TotalAmount.ShouldBe(450m);
        history.Status.ShouldBe(BookingStatus.Confirmed);
    }

    [Fact]
    public void A_cancelled_booking_keeps_its_history_row_and_frees_its_nights()
    {
        var (history, nights) = ReadModelRows.For(Snapshot(BookingStatus.Cancelled), Deluxe);

        nights.ShouldBeEmpty();
        history.Status.ShouldBe(BookingStatus.Cancelled);
    }

    [Fact]
    public async Task Other_arguments_start_the_api_and_an_unknown_verb_prints_the_usage()
    {
        using var output = new StringWriter();

        (await ReadModelCommand.TryRunAsync([], output, TestContext.Current.CancellationToken)).ShouldBeNull();
        (await ReadModelCommand.TryRunAsync(["--urls", "http://+:8080"], output, TestContext.Current.CancellationToken)).ShouldBeNull();
        (await ReadModelCommand.TryRunAsync(["projections", "drop"], output, TestContext.Current.CancellationToken)).ShouldBe(2);
        output.ToString().ShouldContain("usage: projections rebuild|verify");
    }

    private static BookingSnapshot Snapshot(BookingStatus status) => new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), 6, Room.DefaultHotelId, new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 13),
        status, 450m, PriceSource.Static, Now, Now);
}
